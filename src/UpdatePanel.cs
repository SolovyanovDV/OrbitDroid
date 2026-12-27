using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace OrbitDroid {
    public sealed partial class App {
        readonly DispatcherTimer updateTimer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(5)};
        readonly CancellationTokenSource updateLifetime=new CancellationTokenSource();
        Task<GitHubUpdates.Update> checkTask;
        GitHubUpdates.Update pending;
        Forms.ToolStripItem updateItem;
        bool updateOpen;
        string announced;

        void SetUpdateBadge(string tooltip) {
            bool found=pending!=null;
            string version=found?GitHubUpdates.Display(pending.Version):GitHubUpdates.Display(GitHubUpdates.Current);
            Text("UpdateLabel").Text=found?"Обновить до "+version:"Обновления";
            Text("UpdateLabel").Foreground=Color(found?"#AFF8CB":"#D8D6EC");
            Button("Updates").ToolTip=tooltip??("OrbitDroid "+version);
            if(updateItem!=null)updateItem.Text=found?"Установить OrbitDroid "+version+"…":"Проверить обновления…";
        }
        void StartChecks() {
            updateItem=new Forms.ToolStripMenuItem("Проверить обновления…");
            trayMenu.Items.Insert(3,updateItem);
            updateItem.Click+=(s,e)=>ShowUpdates(null);
            tray.BalloonTipClicked+=(s,e)=>ShowUpdates(pending);
            updateTimer.Tick+=async(s,e)=>{
                updateTimer.Interval=TimeSpan.FromHours(6);
                await AutoCheck();
            };
            SetUpdateBadge(null);
            if(GitHubUpdates.Automatic)updateTimer.Start();
        }
        void StopChecks() {
            updateTimer.Stop();
            updateLifetime.Cancel();
        }
        async Task<GitHubUpdates.Update> CheckLatest() {
            if(checkTask==null) {
                var token=updateLifetime.Token;
                checkTask=Task.Run(()=>GitHubUpdates.Latest(GitHubUpdates.Current,token),token);
            }
            var task=checkTask;
            try {
                var result=await task;
                if(!quitting) {
                    pending=result;
                    SetUpdateBadge(result==null?"Установлена последняя стабильная версия":
                        "Доступна версия "+GitHubUpdates.Display(result.Version));
                }
                return result;
            } finally {if(task==checkTask)checkTask=null;}
        }
        async Task AutoCheck() {
            if(quitting || updateOpen || checkingExit || !GitHubUpdates.Automatic)return;
            try {
                var result=await CheckLatest();
                if(result==null || quitting || updateOpen || checkingExit || !GitHubUpdates.Automatic ||
                    announced==result.Tag)return;
                announced=result.Tag;
                if(!busy && Window.IsVisible && Window.IsActive && Window.IsEnabled)ShowUpdates(result);
                else if(tray!=null)tray.ShowBalloonTip(10000,"Доступна OrbitDroid "+GitHubUpdates.Display(result.Version),
                    "Нажмите, чтобы посмотреть обновление и скачать установщик.",Forms.ToolTipIcon.Info);
            } catch(OperationCanceledException){} catch(Exception ex) {
                if(!quitting) {
                    Runtime.Log("Фоновая проверка GitHub • "+ex.GetType().Name);
                    SetUpdateBadge("Не удалось проверить обновления. Нажмите для повторной проверки.");
                }
            }
        }
        static void OpenReleasePage(string url) {
            try {using(var p=Process.Start(new ProcessStartInfo(url){UseShellExecute=true})){}}
            catch(Exception){MessageBox.Show("Не удалось открыть браузер.\n"+url,"OrbitDroid");}
        }
        static bool MonitorAlive(string name) {
            Mutex m;
            if(!Mutex.TryOpenExisting(@"Local\OrbitDroid-"+name,out m))return false;
            m.Dispose();return true;
        }
        async Task<bool> PrepareUpdate(Window owner,TextBlock details) {
            if(Engine.PortOpen()) {
                if(!await Task.Run(()=>Device.IsOurs()))throw new IOException("Не удалось проверить состояние Android. Завершите его работу и повторите попытку.");
                if(MessageBox.Show(owner,"Установщик проверен. Выключить Android и перейти к обновлению?\n\nВсе окна Android закроются. Сохраните изменения перед продолжением.",
                    "Обновление OrbitDroid",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return false;
                details.Text="Завершаем работу Android…";
                await Task.Run(()=>Device.Stop((text,value)=>{}));
                online=false;UpdateState();
            }
            details.Text="Подготовка к запуску мастера…";
            var wait=Stopwatch.StartNew();
            while(MonitorAlive("StartMonitor") || MonitorAlive("WindowMonitor") || MonitorAlive("Device-35")) {
                if(wait.Elapsed.TotalSeconds>18)throw new IOException("Android ещё завершает работу. Повторите попытку через несколько секунд.");
                await Task.Delay(350);
            }
            if(Engine.PortOpen())throw new IOException("Android снова запущен. Перед обновлением выключите Android.");
            return !quitting;
        }
        void ShowUpdates(GitHubUpdates.Update offer) {
            if(quitting || updateOpen || checkingExit || busy || !Window.IsEnabled)return;
            updateOpen=true;
            bool launched=false;
            try {
                Restore();
                var dlg=Dialog("Обновления OrbitDroid",478);
                var panel=(StackPanel)dlg.Content;
                var version=Paragraph("Установлена версия "+GitHubUpdates.Display(GitHubUpdates.Current)+"   ·   GitHub Releases");
                version.Foreground=Color("#676281");version.Margin=new Thickness(0,0,0,18);
                panel.Children.Add(version);
                var status=new TextBlock{FontSize=17,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
                panel.Children.Add(status);
                var details=Paragraph("");panel.Children.Add(details);
                var bar=new ProgressBar{Minimum=0,Maximum=1,Height=5,Foreground=Color("#6049D7"),
                    Background=Color("#E2DDF8"),Margin=new Thickness(0,4,0,14)};
                panel.Children.Add(bar);
                var automatic=new CheckBox{IsChecked=GitHubUpdates.Automatic,Content="Проверять при запуске и каждые 6 часов",
                    Margin=new Thickness(0,5,0,13)};
                panel.Children.Add(automatic);
                automatic.Click+=(s,e)=>{
                    try {
                        GitHubUpdates.Automatic=automatic.IsChecked==true;
                        if(GitHubUpdates.Automatic)updateTimer.Start();else updateTimer.Stop();
                    } catch(Exception ex){automatic.IsChecked=GitHubUpdates.Automatic;MessageBox.Show(dlg,ex.Message,"OrbitDroid");}
                };
                var actions=new DockPanel {LastChildFill=false};
                var primary=DialogButton("Проверить снова",true);
                var close=DialogButton("Закрыть",false);
                DockPanel.SetDock(close,Dock.Right);actions.Children.Add(close);
                actions.Children.Add(primary);panel.Children.Add(actions);
                var link=DialogButton("Релизы на GitHub ↗",false);
                link.Click+=(s,e)=>OpenReleasePage(GitHubUpdates.Page+(offer==null?"latest":"tag/"+offer.Tag));
                panel.Children.Add(link);
                bool loading=false,installing=false,closed=false;
                CancellationTokenSource download=null;
                Action showOffer=()=>{
                    bool found=offer!=null;
                    status.Text=found?"Доступна версия "+GitHubUpdates.Display(offer.Version):"Установлена последняя версия";
                    details.Text=found?String.Format("Установщик для Windows  ·  {0:0.##} МБ\nПосле проверки файла OrbitDroid закроется и откроет мастер установки. Если Android работает, мы запросим подтверждение.",offer.Size/1000000.0):
                        "Новых стабильных версий на GitHub нет.";
                    primary.Content=found?"Скачать и установить":"Проверить снова";
                    close.Content=found?"Позже":"Закрыть";
                    bar.Visibility=Visibility.Collapsed;
                    if(found)announced=offer.Tag;
                };
                Action<Exception> failure=ex=>{
                    offer=null;
                    status.Text="Не удалось обновить OrbitDroid";
                    details.Text=ex is IOException || ex is InvalidDataException || ex is TimeoutException?
                        ex.Message:"Проверьте доступ к GitHub и повторите попытку.";
                    primary.Content="Повторить проверку";close.Content="Закрыть";bar.Visibility=Visibility.Collapsed;
                    Runtime.Log("Обновление GitHub • "+ex.GetType().Name);
                };
                Func<Task> check=async()=>{
                    loading=true;primary.IsEnabled=false;bar.IsIndeterminate=true;bar.Visibility=Visibility.Visible;
                    status.Text="Проверяем обновления…";
                    details.Text=GitHubUpdates.Repo+"  ·  Без входа в аккаунт";
                    try {
                        offer=await CheckLatest();
                        if(!closed)showOffer();
                    } catch(Exception ex){if(!closed)failure(ex);}
                    finally {loading=false;primary.IsEnabled=true;}
                };
                dlg.ContentRendered+=async(s,e)=>{if(offer==null)await check();else showOffer();};
                dlg.Closed+=(s,e)=>closed=true;
                dlg.Closing+=(s,e)=>{
                    if(quitting)return;
                    if(installing || download!=null) {
                        e.Cancel=true;
                        if(download!=null && !installing)download.Cancel();
                    }
                };
                close.Click+=(s,e)=>dlg.Close();
                primary.Click+=async(s,e)=>{
                    if(loading || installing || download!=null)return;
                    if(offer==null){await check();return;}
                    string path=null;
                    primary.IsEnabled=false;automatic.IsEnabled=false;link.IsEnabled=false;
                    close.Content="Отменить";bar.IsIndeterminate=false;bar.Value=0;bar.Visibility=Visibility.Visible;
                    status.Text="Загрузка "+offer.Tag;
                    details.Text="После загрузки проверим размер файла, SHA-256 и версию.";
                    download=CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
                    try {
                        var token=download.Token;
                        var versionInfo=offer;
                        IProgress<double> progress=new Progress<double>(p=>bar.Value=p);
                        path=await Task.Run(()=>GitHubUpdates.Download(versionInfo,token,progress.Report),token);
                        token.ThrowIfCancellationRequested();
                        installing=true;close.IsEnabled=false;bar.IsIndeterminate=true;
                        status.Text="Установщик проверен";
                        if(!await PrepareUpdate(dlg,details)){showOffer();return;}
                        GitHubUpdates.StartSetup(versionInfo,path);
                        launched=true;path=null;
                    } catch(OperationCanceledException){if(!closed)showOffer();}
                    catch(Exception ex){if(!closed)failure(ex);}
                    finally {
                        GitHubUpdates.Discard(path);
                        download.Dispose();download=null;installing=false;
                        primary.IsEnabled=close.IsEnabled=automatic.IsEnabled=link.IsEnabled=true;
                        if(launched)dlg.Close();
                    }
                };
                dlg.ShowDialog();
            } finally {updateOpen=false;}
            if(launched)ExitLibrary();
        }
    }
}
