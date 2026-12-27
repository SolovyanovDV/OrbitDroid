using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using Windows.UI.Shell;
using Windows.Foundation;

namespace OrbitDroid {
    public sealed class Pinning {
        readonly Window view;
        readonly Entry entry;
        readonly string link;
        readonly TextBlock body,hint;
        readonly Button request;
        bool available, pinned, busy;
        public static void Open(Entry selected) {
            var target=AppTarget.Ensure(selected.Package);
            Shortcuts.Register(selected);
            using(var p=Process.Start(new ProcessStartInfo(target,"--taskbar "+selected.Package){
                WorkingDirectory=Path.GetDirectoryName(target),UseShellExecute=false,CreateNoWindow=true
            })) {}
        }
        public static int Run(string package) {
            if(!Engine.IsPackage(package))throw new ArgumentException("Проверьте имя пакета Android.");
            var id=Taskbar.Id(package);
            Marshal.ThrowExceptionForHR(Taskbar.SetCurrentProcessExplicitAppUserModelID(id));
            var selected=Engine.Cached().FirstOrDefault(a=>a.Package==package);
            if(selected==null)throw new InvalidOperationException("Приложение не найдено. Обновите список в OrbitDroid.");
            var app=new Application();
            var dialog=new Pinning(selected);
            return app.Run(dialog.view);
        }
        Pinning(Entry selected) {
            entry=selected;
            link=Shortcuts.Register(entry);
            using(var markup=Assembly.GetExecutingAssembly().GetManifestResourceStream("Pin.xaml"))
                view=(Window)XamlReader.Load(markup);
            view.Title=Shortcuts.Clean(entry.Name)+" — панель задач";
            var label=(TextBlock)view.FindName("Label");
            label.Text=entry.Name;
            label.ToolTip=entry.Package;
            var img=(Image)view.FindName("Logo");
            if(!String.IsNullOrEmpty(entry.Icon)) {
                using(var data=new MemoryStream(Convert.FromBase64String(entry.Icon))) {
                    var bmp=new BitmapImage();
                    bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;
                    bmp.StreamSource=data;bmp.DecodePixelWidth=112;bmp.EndInit();
                    bmp.Freeze();view.Icon=bmp;img.Source=bmp;
                }
            } else img.Visibility=Visibility.Collapsed;
            body=(TextBlock)view.FindName("Body");
            hint=(TextBlock)view.FindName("Hint");
            request=(Button)view.FindName("Request");
            var locate=(Button)view.FindName("Locate");
            locate.Click+=(s,e)=>{
                try {
                    if(!File.Exists(link))Shortcuts.Register(entry);
                    using(var p=Process.Start("explorer.exe","/select,\""+link+"\"")) {}
                } catch(Exception ex) {body.Text=ex.Message;}
            };
            request.Click+=async(s,e)=>{
                if(busy)return;
                if(pinned){view.Close();return;}
                if(!available) {
                    try {
                        var exe=AppTarget.Ensure(entry.Package);
                        using(var p=Process.Start(new ProcessStartInfo(exe,"--launch "+entry.Package){UseShellExecute=false,CreateNoWindow=true})) {}
                        view.Close();
                    } catch(Exception ex) {body.Text=ex.Message;}
                    return;
                }
                await RequestFromUser();
            };
            view.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape && !busy)view.Close();};
            view.ContentRendered+=async(s,e)=>{
                view.Activate();
                await CheckSupport();
            };
        }
        static async Task<bool> WaitForResult(IAsyncOperation<bool> operation) {
            try {
                while(operation.Status==AsyncStatus.Started)await Task.Delay(60);
                return operation.GetResults();
            } finally {operation.Close();}
        }
        void ShowState(bool allowed,bool already) {
            available=allowed; pinned=already;
            request.IsEnabled=true;
            hint.Text="В меню «Пуск» найдите «"+Path.GetFileNameWithoutExtension(link)+"». Нажмите правой кнопкой и выберите «Дополнительно» → «Закрепить на панели задач».";
            if(already) {
                body.Text="Приложение уже закреплено. Его можно открыть с панели задач даже после выключения Android.";
                request.Content="Готово";
                hint.Text="Чтобы открепить приложение, щёлкните его значок на панели задач правой кнопкой мыши.";
            } else if(allowed) {
                request.Content="Закрепить на панели задач";
                body.Text="Нажмите кнопку и подтвердите закрепление в Windows. Значок будет открывать это приложение напрямую.";
            } else {
                request.Content="Открыть приложение";
                body.Text="Откройте приложение, щёлкните его значок на панели задач правой кнопкой и выберите «Закрепить на панели задач».";
            }
        }
        async Task CheckSupport() {
            try {
                bool supported=false;
                for(int n=0;n<6 && view.IsVisible;n++) {
                    if(n!=0)await Task.Delay(240);
                    if(!view.IsVisible)return;
                    var manager=TaskbarManager.GetDefault();
                    if(!manager.IsSupported)break;
                    if(await WaitForResult(manager.IsCurrentAppPinnedAsync())) {ShowState(false,true);return;}
                    if(manager.IsPinningAllowed && view.IsActive){supported=true;break;}
                }
                ShowState(supported,false);
            } catch(Exception ex) {Runtime.Log("Проверка закрепления: "+ex.Message);ShowState(false,false);}
        }
        async Task RequestFromUser() {
            // Invoked only by the explicit button click in this app's foreground window.
            if(!view.IsActive || busy || !available || pinned)return;
            busy=true;request.IsEnabled=false;
            try {
                var manager=TaskbarManager.GetDefault();
                if(!manager.IsPinningAllowed){ShowState(false,false);return;}
                bool accepted=await WaitForResult(manager.RequestPinCurrentAppAsync());
                ShowState(false,accepted);
                if(accepted)body.Text="Приложение закреплено на панели задач. Теперь его можно запускать одним щелчком.";
            } catch(Exception ex){ Runtime.Log("Закрепление: "+ex.Message);ShowState(false,false); }
            finally {busy=false;request.IsEnabled=true;}
        }
    }
}
