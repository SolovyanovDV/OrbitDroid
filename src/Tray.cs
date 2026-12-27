using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

namespace OrbitDroid {
    public sealed partial class App {
        const string ShowEvent=@"Local\OrbitDroid-ShowLibrary";
        const string Instance=@"Local\OrbitDroid-Launcher-v1";
        Forms.NotifyIcon tray;
        Forms.ContextMenuStrip trayMenu;
        Drawing.Icon trayIcon;
        EventWaitHandle showEvent;
        RegisteredWaitHandle showListener;
        bool quitting, checkingExit;

        static bool ShowExisting() {
            try {
                using(var signal=EventWaitHandle.OpenExisting(ShowEvent))return signal.Set();
            } catch(WaitHandleCannotBeOpenedException){return false;}
        }
        static void EnsureTray() {
            try {
                Mutex guard;
                if(Mutex.TryOpenExisting(Instance,out guard)){guard.Dispose();return;}
                using(var host=Process.Start(new ProcessStartInfo(Shortcuts.Host(),"--tray") {
                    UseShellExecute=false,CreateNoWindow=true
                })) {}
            } catch(Exception ex){ Runtime.Log("Область уведомлений • "+ex.Message); }
        }
        void Restore() {
            if(quitting)return;
            if(!Window.IsVisible)Window.Show();
            if(Window.WindowState==WindowState.Minimized)Window.WindowState=WindowState.Normal;
            Window.Activate();
            Engine.Activate(new System.Windows.Interop.WindowInteropHelper(Window).Handle);
        }
        void UpdateTray() {
            if(tray==null)return;
            tray.Text=busy?"OrbitDroid • Выполняется операция":online?"OrbitDroid • Android работает":"OrbitDroid";
        }
        void CreateTray() {
            showEvent=new EventWaitHandle(false,EventResetMode.AutoReset,ShowEvent);
            showListener=ThreadPool.RegisterWaitForSingleObject(showEvent,
                (s,t)=>Window.Dispatcher.BeginInvoke(new Action(Restore)),null,Timeout.Infinite,false);
            trayIcon=Drawing.Icon.ExtractAssociatedIcon(typeof(App).Assembly.Location);
            trayMenu=new Forms.ContextMenuStrip{ShowImageMargin=false};
            var open=trayMenu.Items.Add("Открыть OrbitDroid");
            open.Font=new Drawing.Font(open.Font,Drawing.FontStyle.Bold);
            open.Click+=(s,e)=>Restore();
            var install=trayMenu.Items.Add("Установить APK…");
            install.Click+=(s,e)=>{if(!busy && !updateOpen){Restore();SelectApk();}};
            var power=trayMenu.Items.Add("Запустить Android");
            power.Click+=async(s,e)=>{
                if(busy || updateOpen)return;
                Restore();
                if(online)await Shutdown();else await Connect();
            };
            trayMenu.Items.Add(new Forms.ToolStripSeparator());
            var quit=trayMenu.Items.Add("Выйти из OrbitDroid");
            quit.Click+=async(s,e)=>await Quit();
            trayMenu.Opening+=(s,e)=>{
                power.Text=online?"Выключить Android…":Runtime.Installed?"Запустить Android":"Настроить Android…";
                power.Enabled=install.Enabled=quit.Enabled=!busy && !checkingExit && !updateOpen && Window.IsEnabled;
                if(updateItem!=null)updateItem.Enabled=quit.Enabled;
            };
            tray=new Forms.NotifyIcon {Icon=trayIcon,ContextMenuStrip=trayMenu};
            tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)Restore();};
            UpdateTray();
            tray.Visible=true;
        }
        async Task Quit() {
            if(busy || checkingExit || quitting || updateOpen)return;
            checkingExit=true;
            try {
                if(await Task.Run(()=>Device.IsOurs())) {
                    if(busy)return;
                    Restore();
                    if(busy)return;
                    if(MessageBox.Show(Window,"Выключить Android и выйти из OrbitDroid?\n\nВсе окна приложений закроются. Сохраните изменения перед выходом.",
                        "Выход из OrbitDroid",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                    await Work(async token=>{
                        await Task.Run(()=>Device.Stop(Progress));online=false;
                    },false,false);
                    if(online || Engine.PortOpen())return;
                }
                if(!busy)ExitLibrary();
            } catch(Exception ex){Restore();Error(ex);}
            finally {checkingExit=false;}
        }
        void ExitLibrary() {
            quitting=true;
            monitor.Stop();
            DisposeTray();
            Application.Current.Shutdown();
        }
        void DisposeTray() {
            StopChecks();
            if(showListener!=null){showListener.Unregister(null);showListener=null;}
            if(showEvent!=null){showEvent.Dispose();showEvent=null;}
            if(tray!=null){tray.Visible=false;tray.Dispose();tray=null;}
            if(trayMenu!=null){trayMenu.Dispose();trayMenu=null;}
            if(trayIcon!=null){trayIcon.Dispose();trayIcon=null;}
        }
        int RunLibrary(Application wpf,bool hidden) {
            wpf.MainWindow=Window;
            wpf.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            wpf.SessionEnding+=(s,e)=>{quitting=true;monitor.Stop();DisposeTray();};
            try {
                CreateTray();
                StartChecks();
                if(hidden) {
                    online=Runtime.Installed && Engine.PortOpen();
                    UpdateState();
                    monitor.Start();
                } else Window.Show();
                return wpf.Run();
            } finally { DisposeTray(); }
        }
    }
}
