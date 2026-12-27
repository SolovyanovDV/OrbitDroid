using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("OrbitDroid")]
[assembly: AssemblyDescription("Android 15 для Windows")]
[assembly: AssemblyVersion("1.6.0.0")]
[assembly: AssemblyProduct("OrbitDroid")]
[assembly: AssemblyFileVersion("1.6.0.0")]

namespace OrbitDroid {
    public sealed partial class App {
        public Window Window;
        public readonly Engine Device=new Engine();
        readonly string favoriteFile=Path.Combine(Runtime.Root,"favorites.txt");
        readonly HashSet<string> favorites=new HashSet<string>();
        readonly DispatcherTimer monitor=new DispatcherTimer { Interval=TimeSpan.FromSeconds(4) };
        long libraryStamp=Engine.LibraryStamp;
        List<Entry> apps=Engine.Cached();
        readonly Dictionary<string,BitmapImage> icons=new Dictionary<string,BitmapImage>();
        string group="All";
        bool busy, online, polling, canCancel, started;
        CancellationTokenSource cancellation;
        readonly string initialPath;
        readonly string[] filters={"All","Mine","Stars","BuiltIn"};
        readonly string[] controls={"Install","Settings","Power","Refresh","Store","Cards","Updates"};
        const string Hint="Ищите приложения в меню «Пуск» по названию или слову Android";
        string shortcutResult;
        public T Get<T>(string name) where T:class { return (T)Window.FindName(name); }
        Button Button(string name) { return Get<Button>(name); }
        TextBlock Text(string name) { return Get<TextBlock>(name); }
        static Brush Color(string color) { return (Brush)new BrushConverter().ConvertFromString(color); }
        void Visible(string name,bool value) { Get<UIElement>(name).Visibility=value ? Visibility.Visible : Visibility.Collapsed; }
        void Notice(string message) {
            Text("Notice").Text=message;
            Text("Notice").ToolTip=message;
        }
        public App(string path=null) {
            using(var x=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml")) Window=(Window)XamlReader.Load(x);
            initialPath=path;
            if(File.Exists(favoriteFile)) foreach(var pkg in File.ReadAllLines(favoriteFile)) if(Engine.IsPackage(pkg)) favorites.Add(pkg);
            Button("Install").Click+=(s,e)=>SelectApk();
            Button("Store").Click+=async(s,e)=>await OpenApp(Engine.Play,"Google Play");
            Button("Refresh").Click+=async(s,e)=>await Connect();
            Button("Power").Click+=async(s,e)=>{if(online)await Shutdown();else await Connect();};

            Button("Settings").Click+=(s,e)=>Settings();
            Button("Updates").Click+=(s,e)=>ShowUpdates(pending);
            Button("Help").Click+=(s,e)=>Help();
            Button("Cancel").Click+=(s,e)=>{ if(canCancel && cancellation!=null) cancellation.Cancel(); };
            foreach(string filter in filters) {
                var tag=filter;
                Button(filter).Click+=(s,e)=>{group=tag;Render(true);};
            }
            Button("Clear").Click+=(s,e)=>{ Get<TextBox>("Search").Clear(); Get<TextBox>("Search").Focus(); };
            Get<TextBox>("Search").TextChanged+=(s,e)=>Render(true);
            Get<ScrollViewer>("Scroll").ScrollChanged+=(s,e)=>ResizeGrid();
            Get<ScrollViewer>("Scroll").SizeChanged+=(s,e)=>ResizeGrid();
            Window.PreviewKeyDown+=async(s,e)=>{
                if(e.Key==Key.Escape) Get<TextBox>("Search").Clear();
                if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control) {Get<TextBox>("Search").Focus();Get<TextBox>("Search").SelectAll();e.Handled=true;}
                if(e.Key==Key.F5 && !busy){ e.Handled=true;await Connect(); }
                if(e.Key==Key.O && Keyboard.Modifiers==ModifierKeys.Control && !busy) {e.Handled=true;SelectApk();}
            };
            Window.PreviewDragOver+=(s,e)=>{
                bool ok=!busy && DragFile(e)!=null;
                Visible("DropArea",ok);
                e.Effects=ok?DragDropEffects.Copy:DragDropEffects.None;
                e.Handled=true;
            };
            Window.DragLeave+=(s,e)=>Visible("DropArea",false);
            Window.PreviewDrop+=async(s,e)=>{
                Visible("DropArea",false); e.Handled=true;
                var file=DragFile(e);
                if(file!=null && !busy) await RequestApk(file);
            };
            Window.Closing+=(s,e)=>{
                if(quitting)return;
                if(tray!=null) {
                    e.Cancel=true;
                    Window.Hide();
                    return;
                }
                if(busy) {
                    e.Cancel=true;
                    if(canCancel && cancellation!=null) cancellation.Cancel();
                    Notice("Дождитесь завершения операции перед выходом");
                } else { monitor.Stop(); }
            };
            monitor.Tick+=async(s,e)=>await Poll();
            Window.ContentRendered+=async(s,e)=>{
                if(started)return;
                started=true; monitor.Start();
                if(!String.IsNullOrEmpty(initialPath)) await RequestApk(initialPath);
                else {
                    await Poll();
                    if(!online && !busy && Runtime.Installed && apps.Count>0) {
                        var known=apps;
                        int errors=await Task.Run(()=>Shortcuts.SyncStart(known,false));
                        if(errors!=0 && !busy) Notice("Не все ярлыки добавлены в «Пуск». Нажмите F5 для повторной попытки.");
                    }
                }
            };
            UpdateState();
            Render(true);
            Notice(Hint);
        }
        public bool Busy { get {return busy;} }
        public bool Online { get {return online;} }
        static string DragFile(DragEventArgs args) {
            string[] items=args.Data.GetData(DataFormats.FileDrop) as string[];
            if(items!=null && items.Length==1 && items[0].EndsWith(".apk",StringComparison.OrdinalIgnoreCase)) return items[0];
            return null;
        }
        void UpdateState() {
            bool installed=Runtime.Installed;
            if(!installed) online=false;
            Text("State").Text=busy?"Выполняется…":!installed?"Не установлен":online?"Работает в фоне":"Выключен";
            Text("PowerText").Text=!installed?"Установить":online?"Выключить Android":"Запустить";
            Text("PowerIcon").Text=online?"\uE7E8":"\uE768";
            Get<System.Windows.Shapes.Ellipse>("Lamp").Fill=Color(busy?"#FFD385":online?"#ABFFCB":"#AAA5C8");

            foreach(string id in controls) Get<UIElement>(id).IsEnabled=!busy;
            Visible("Bar",busy);
            Visible("Cancel",busy && canCancel);
            Button("Refresh").ToolTip=online?"Обновить список (F5)":"Запустить Android и обновить список (F5)";
            UpdateTray();
        }
        async Task Poll() {
            if(polling || busy || updateOpen || !Runtime.Installed) return;
            polling=true;
            try {
                bool was=online;
                bool connected=await Task.Run(()=>Device.Ready());
                if(busy || updateOpen || online!=was) return;
                if(was==connected) {
                    if(connected) {
                        StartMenu.EnsureWatching();
                        long stamp=Engine.LibraryStamp;
                        if(stamp!=libraryStamp) {
                            var current=Engine.Cached();
                            if(current.Count>0) {
                                libraryStamp=stamp;
                                apps=current;icons.Clear();Render(false);
                                Notice("Список приложений обновлён. "+Hint);
                            }
                        }
                    }
                    return;
                }
                online=connected;UpdateState();
                if(online) await Connect();
                else Notice("Android выключен. Для запуска нажмите на значок приложения.");
            } catch(Exception ex) { Runtime.Log(ex.Message); } finally {polling=false;}
        }
        void ResizeGrid() {
            var scroll=Get<ScrollViewer>("Scroll");
            double width=scroll.ViewportWidth;
            if(width<100) return;
            var panel=Get<WrapPanel>("Cards");
            double cell=Math.Floor(width/Math.Max(1,Math.Floor(width/121.0)));
            if(panel.ItemWidth!=cell) panel.ItemWidth=cell;
            double height=Math.Max(111,Math.Min(148,Math.Floor((scroll.ViewportHeight-1)/3)));
            if(panel.ItemHeight!=height) panel.ItemHeight=height;
        }
        BitmapImage IconFor(Entry item) {
            BitmapImage bmp;
            if(icons.TryGetValue(item.Package,out bmp)) return bmp;
            if(String.IsNullOrEmpty(item.Icon)) return null;
            try {
                using(var stream=new MemoryStream(Convert.FromBase64String(item.Icon))) {
                    bmp=new BitmapImage();
                    bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;
                    bmp.StreamSource=stream;bmp.DecodePixelWidth=112;bmp.EndInit();
                    bmp.Freeze();icons[item.Package]=bmp;
                    return bmp;
                }
            } catch(Exception) { return null; }
        }
        void MakeShortcut(Entry app) {
            try {
                var path=Shortcuts.Create(app);
                Notice("Ярлык на рабочем столе   •   "+Path.GetFileNameWithoutExtension(path));
            } catch(Exception ex){Error(ex);}
        }
        UIElement Tile(Entry app) {
            bool marked=favorites.Contains(app.Package);
            var grid=new Grid {Margin=new Thickness(4)};
            var launch=new Button {Style=(Style)Window.Resources["Button"],Padding=new Thickness(4),ToolTip=app.Name+"\n"+app.Package+"\nПравый щелчок — панель задач и ярлыки",HorizontalContentAlignment=HorizontalAlignment.Stretch};
            var menu=new ContextMenu();
            var open=new MenuItem{Header="Открыть",FontWeight=FontWeights.SemiBold};
            open.Click+=async(s,e)=>await OpenApp(app.Package,app.Name);
            var shortcut=new MenuItem{Header="Создать ярлык на рабочем столе"};
            shortcut.Icon=new TextBlock{FontFamily=new FontFamily("Segoe MDL2 Assets"),Text="\uE7F4",FontSize=15};
            shortcut.Click+=(s,e)=>MakeShortcut(app);
            var pinTaskbar=new MenuItem{Header="Закрепить на панели задач…"};
            pinTaskbar.Icon=new TextBlock{FontFamily=new FontFamily("Segoe MDL2 Assets"),Text="\uE718",FontSize=15};
            pinTaskbar.Click+=(s,e)=>{try {Pinning.Open(app);}catch(Exception ex){Error(ex);}};
            menu.Items.Add(open);menu.Items.Add(new Separator());menu.Items.Add(pinTaskbar);menu.Items.Add(shortcut);
            grid.ContextMenu=menu;
            var stack=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            var bitmap=IconFor(app);
            if(bitmap!=null) {
                var image=new Image{Source=bitmap, Width=56,Height=56,Stretch=Stretch.Uniform};
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                stack.Children.Add(image);
            } else {
                stack.Children.Add(new Border {Background=Color("#EAE6FE"),Width=56,Height=56,CornerRadius=new CornerRadius(18),
                    Child=new TextBlock {Text=app.Name.Substring(0,1).ToUpperInvariant(),FontSize=26,Foreground=Color("#6246DC"),
                      VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center}});
            }
            stack.Children.Add(new TextBlock{Text=app.Name, FontSize=13, FontWeight=FontWeights.SemiBold, Margin=new Thickness(2,8,2,0),TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
            launch.Content=stack;
            launch.Click+=async(s,e)=>await OpenApp(app.Package,app.Name);
            grid.Children.Add(launch);
            var pin=new Button {Style=(Style)Window.Resources["Button"],Content=marked?"\uE735":"\uE734",
                FontFamily=new FontFamily("Segoe MDL2 Assets"),FontWeight=FontWeights.Normal,FontSize=14,
                VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Right,
                Padding=new Thickness(5), Margin=new Thickness(0,2,2,0), Foreground=Color(marked?"#6746DC":"#87839F"),
                Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,Opacity=marked?1:0,
                ToolTip=marked?"Убрать из избранного":"В избранное"};
            grid.MouseEnter+=(s,e)=>pin.Opacity=1;
            grid.MouseLeave+=(s,e)=>pin.Opacity=marked || pin.IsFocused ? 1:0;
            pin.GotFocus+=(s,e)=>pin.Opacity=1;
            pin.LostFocus+=(s,e)=>pin.Opacity=marked || grid.IsMouseOver ? 1:0;
            pin.Click+=(s,e)=>{
                if(marked)favorites.Remove(app.Package);else favorites.Add(app.Package);
                try {Directory.CreateDirectory(Runtime.Root);File.WriteAllLines(favoriteFile,favorites,Runtime.Utf);Render(false);}
                catch(Exception ex){Error(ex);}
            };
            grid.Children.Add(pin);
            var desktop=new Button {Style=(Style)Window.Resources["Button"],Content="\uE7F4",
                FontFamily=new FontFamily("Segoe MDL2 Assets"),FontWeight=FontWeights.Normal,FontSize=15,
                VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,
                Padding=new Thickness(5), Margin=new Thickness(2,2,0,0),Foreground=Color("#6043CB"),
                Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,Opacity=0,
                ToolTip="Создать ярлык на рабочем столе"};
            grid.MouseEnter+=(s,e)=>desktop.Opacity=1;
            grid.MouseLeave+=(s,e)=>desktop.Opacity=desktop.IsFocused?1:0;
            desktop.GotFocus+=(s,e)=>desktop.Opacity=1;
            desktop.LostFocus+=(s,e)=>desktop.Opacity=grid.IsMouseOver?1:0;
            desktop.Click+=(s,e)=>MakeShortcut(app);
            grid.Children.Add(desktop);
            return grid;
        }
        void Render(bool top) {
            foreach(var name in filters) Button(name).Tag=name==group?"selected":null;
            var search=Get<TextBox>("Search").Text.Trim();
            Visible("Placeholder",Get<TextBox>("Search").Text.Length==0);
            Visible("Clear",Get<TextBox>("Search").Text.Length!=0);
            var filtered=apps.Where(a=>(group=="All" || (group=="Mine"&&!a.SystemApp) ||
                (group=="Stars"&&favorites.Contains(a.Package)) || (group=="BuiltIn"&&a.SystemApp)) &&
                (a.Name.IndexOf(search,StringComparison.CurrentCultureIgnoreCase)>=0 ||
                 a.Package.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0))
                .OrderBy(a=>a.SystemApp).ThenBy(a=>a.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
            var cards=Get<WrapPanel>("Cards");
            cards.Children.Clear();
            foreach(var item in filtered) cards.Children.Add(Tile(item));
            Text("Count").Text=filtered.Count.ToString();
            Visible("Empty",filtered.Count==0);
            bool finding=search.Length!=0, stars=group=="Stars", mine=group=="Mine";
            Text("EmptyTitle").Text=finding?"Ничего не найдено":stars?"Избранное пока пусто":mine?"Нет установленных приложений":"Подключите Android";
            Text("EmptyDetails").Text=finding?"Попробуйте другое название или выберите «Все».":stars?"Наведите курсор на приложение и нажмите на звёздочку.":mine?"Выберите APK или установите приложение из Google Play.":Runtime.Installed?"Нажмите «Запустить», чтобы загрузить список приложений.":"Нажмите «Установить», чтобы загрузить Android 15 с Google Play.";
            if(top)Get<ScrollViewer>("Scroll").ScrollToHome();
            ResizeGrid();
        }
        void Progress(string message,double value) {
            Window.Dispatcher.Invoke(()=>{
                Notice(message);
                var bar=Get<ProgressBar>("Bar");
                bar.IsIndeterminate=value<0;
                if(value>=0) bar.Value=value;
            });
        }
        void Error(Exception ex) {
            Runtime.Log(ex.ToString());
            Notice("Не удалось завершить операцию. Подробности в журнале.");
            MessageBox.Show(Window,ex.Message,"OrbitDroid",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        bool Agree() {
            if(Runtime.Installed) return true;
            var dlg=Dialog("Установка Android 15",520);
            var content=(StackPanel)dlg.Content;
            content.Children.Add(Paragraph("OrbitDroid загрузит Android Emulator, ADB и образ Android 15 с Google Play с серверов Google. При запуске приложений также загружается scrcpy 5.2 с GitHub. Всего около 2,24 ГБ. Требуется 14 ГБ свободного места.\n\nПапка данных\n"+Runtime.Root));
            var terms=DialogButton("Прочитать условия Google Android SDK",false);
            terms.Click+=(s,e)=>Process.Start("https://developer.android.com/studio/terms");
            content.Children.Add(terms);
            var accept=new CheckBox{Content="Я принимаю условия лицензии Google Android SDK",Margin=new Thickness(0,19,0,10)};
            content.Children.Add(accept);
            var ok=DialogButton("Скачать и установить",true);
            ok.IsEnabled=false;
            accept.Checked+=(s,e)=>ok.IsEnabled=true; accept.Unchecked+=(s,e)=>ok.IsEnabled=false;
            ok.Click+=(s,e)=>dlg.DialogResult=true;
            content.Children.Add(ok);
            return dlg.ShowDialog()==true;
        }
        async Task Work(Func<CancellationToken,Task> job,bool allowCancel=true,bool setup=true) {
            if(busy || (setup && !Agree())) return;
            busy=true;canCancel=allowCancel;cancellation=new CancellationTokenSource();
            var token=cancellation.Token;
            UpdateState();
            try {
                if(setup && !Runtime.Installed) await Task.Run(()=>Runtime.Install(Progress,token,null));
                if(setup) {
                    await Task.Run(()=>Device.Start(Progress,token));
                    online=true;
                }
                token.ThrowIfCancellationRequested();
                canCancel=false;UpdateState();
                await job(token);
            } catch(OperationCanceledException) {Notice("Операция отменена. Уже запущенное устройство продолжит работу.");}
            catch(Exception ex) {Error(ex);}
            finally {busy=false;canCancel=false;cancellation.Dispose();cancellation=null;UpdateState();}
        }
        async Task LoadList() {
            Progress("Обновление библиотеки…",-1);
            apps=await Task.Run(()=>Device.Library());
            libraryStamp=Engine.LibraryStamp;
            icons.Clear(); Render(false);
            shortcutResult=Device.MenuErrors==0?Device.DesktopNotice:
                "Не все ярлыки добавлены в «Пуск». Нажмите F5 для повторной попытки.";
        }
        public async Task Connect() {
            await Work(async token=>{
                await LoadList();
                Notice(shortcutResult??Hint);

            });
        }
        public async Task OpenApp(string package,string name) {
            await Work(async token=>{
                Progress("Запуск • "+name,-1);
                await Task.Run(()=>Device.Launch(package));
                if(apps.Count==0) await LoadList();
                Notice("Открыто в отдельном окне   •   "+name);
            });
        }
        async Task Shutdown() {
            if(MessageBox.Show(Window,"Выключить Android? Сохраните изменения в открытых приложениях.","OrbitDroid",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            await Work(async token=>{
                await Task.Run(()=>Device.Stop(Progress));online=false;
                Notice("Android выключен. Для запуска нажмите на значок приложения.");
            },false,false);
        }
        async void SelectApk() {
            var fd=new OpenFileDialog{Title="Выберите приложение Android",Filter="Приложение Android (*.apk)|*.apk",Multiselect=false,CheckFileExists=true};
            if(fd.ShowDialog(Window)==true) await RequestApk(fd.FileName);
        }
        async Task RequestApk(string file) {
            if(busy) return;
            try{Engine.CheckApk(file);}catch(Exception ex){Error(ex);return;}
            if(MessageBox.Show(Window,"Установить в OrbitDroid этот APK?\n\n"+file+"\n\nЕсли приложение уже установлено, Android попробует его обновить. Продолжайте, только если доверяете источнику файла.",
                "Установка APK",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                await AddApk(file);
        }
        public async Task AddApk(string file) {
            await Work(async token=>{
                await LoadList();
                var before=new HashSet<string>(apps.Select(a=>a.Package));
                Progress("Установка • "+Path.GetFileName(file),-1);
                await Task.Run(()=>Device.InstallApk(file));
                await LoadList();
                var added=apps.Where(a=>!before.Contains(a.Package)).ToArray();
                group="Mine"; Get<TextBox>("Search").Clear();Render(true);
                if(added.Length==1) {
                    var item=added[0];
                    Notice("Установлено   •   "+item.Name+". "+(shortcutResult??"Нажмите на значок для запуска."));
                } else Notice("APK установлен. У обновлений и фоновых служб может не быть нового значка.");
            });
        }
        Window Dialog(string title,int width) {
            var content=new StackPanel{Margin=new Thickness(26,22,26,24)};
            content.Children.Add(new TextBlock{Text=title,FontSize=22,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,9)});
            var dlg=new Window{Owner=Window,Title="OrbitDroid",WindowStartupLocation=WindowStartupLocation.CenterOwner,
                ResizeMode=ResizeMode.NoResize,Width=width,SizeToContent=SizeToContent.Height,Content=content,
                Background=Window.Background,Foreground=Window.Foreground,FontFamily=Window.FontFamily,FontSize=14,ShowInTaskbar=false};
            dlg.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)dlg.Close();};
            return dlg;
        }
        TextBlock Paragraph(string text) {
            return new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,LineHeight=21,Margin=new Thickness(0,4,0,11)};
        }
        Button DialogButton(string title,bool primary) {
            return new Button{Content=title,Margin=new Thickness(0,6,0,0),Style=(Style)Window.Resources[primary?"Accent":"Button"]};
        }
        void Settings() {
            var dlg=Dialog("Параметры",500);
            var panel=(StackPanel)dlg.Content;
            panel.Children.Add(Paragraph("Android 15 с Google Play  ·  Отдельные окна\n4 ядра, 4 ГБ оперативной памяти, 8 ГБ для данных"));
            var autoLinks=new CheckBox{Content="Создавать ярлыки новых приложений на рабочем столе",IsChecked=Shortcuts.Auto,Margin=new Thickness(0,8,0,0)};
            panel.Children.Add(autoLinks);
            panel.Children.Add(Paragraph("Меню «Пуск» обновляется автоматически независимо от этой настройки. В поиске Windows введите название приложения или слово Android."));
            var gpu=new CheckBox{Content="Программная графика",IsChecked=File.Exists(Engine.Graphics),Margin=new Thickness(0,9,0,1)};
            panel.Children.Add(gpu);
            panel.Children.Add(Paragraph("Включите, если окна приложений остаются чёрными. Изменение вступит в силу после выключения и запуска Android."));
            var folder=DialogButton("Открыть папку данных",false);
            folder.Click+=(s,e)=>{Directory.CreateDirectory(Runtime.Root);Process.Start("explorer.exe","\""+Runtime.Root+"\"");};
            panel.Children.Add(folder);
            var log=DialogButton("Открыть журнал",false);
            log.Click+=(s,e)=>{Runtime.Log("OrbitDroid "+GitHubUpdates.Display(GitHubUpdates.Current));Process.Start("notepad.exe","\""+Runtime.LogFile+"\"");};
            panel.Children.Add(log);
            var save=DialogButton("Сохранить",true);
            save.Click+=(s,e)=>dlg.DialogResult=true;
            panel.Children.Add(save);
            if(dlg.ShowDialog()==true) {
                try {
                    Directory.CreateDirectory(Runtime.Root);
                    Shortcuts.Auto=autoLinks.IsChecked==true;
                    if(gpu.IsChecked==true)File.WriteAllText(Engine.Graphics,"software");
                    else if(File.Exists(Engine.Graphics))File.Delete(Engine.Graphics);
                    Notice("Параметры сохранены.");
                } catch(Exception ex){Error(ex);}
            }
        }
        void Help() {
            var dlg=Dialog("Как пользоваться",510);
            var panel=(StackPanel)dlg.Content;
            panel.Children.Add(Paragraph("Крестик сворачивает библиотеку в трей. Щёлкните значок OrbitDroid рядом с часами, чтобы вернуть окно. Для выхода нажмите значок правой кнопкой и выберите «Выйти из OrbitDroid».\n\nПравый щелчок по приложению в библиотеке позволяет закрепить его на панели задач или создать ярлык."));
            panel.Children.Add(Paragraph("Откройте «Пуск» и введите название приложения. Выберите результат с пометкой «(Android)». OrbitDroid запустит Android в фоне и откроет отдельное окно.\n\nПеретащите APK в окно или нажмите Ctrl+O. Для загрузки из Google Play войдите в аккаунт в окне Android. Библиотека и меню «Пуск» обновляются автоматически. Нажмите F5, чтобы обновить их сразу. Ctrl+F открывает поиск в библиотеке.\n\nПовторный запуск возвращает окно приложения. Правая кнопка мыши в нём работает как «Назад». Закрытие окна не затрагивает остальные приложения. Чтобы закрыть все окна и освободить память, нажмите «Выключить Android».\n\nУдалить приложение можно в настройках Android. Некоторые приложения ограничивают работу на эмуляторах."));
            var ok=DialogButton("Понятно",true);ok.Click+=(s,e)=>dlg.Close();panel.Children.Add(ok);
            dlg.ShowDialog();
        }
        [STAThread]
        public static int Main(string[] args) {
            if(args.Length==1 && Deployment.IsMaintenance(args[0]))return Deployment.Maintain(args[0]);
            if(args.Length==1 && args[0]=="--sync-start")return StartMenu.Initialize();
            if(args.Length==1 && args[0]=="--watch-start"){StartMenu.Watch();return 0;}
            try {
                if(args.Length==2 && args[0]=="--taskbar")return Pinning.Run(args[1]);
                if(args.Length==0) {
                    var package=AppTarget.ImplicitPackage();
                    if(package!=null)args=new[]{"--launch",package};
                }
            } catch(Exception ex) {
                Runtime.Log(ex.ToString());MessageBox.Show(ex.Message,"OrbitDroid",MessageBoxButton.OK,MessageBoxImage.Warning);return 1;
            }
            if(args.Length==1 && args[0]=="--watch-windows") { AppWindows.Watch();return 0; }
            if(args.Length>0 && args[0]=="--launch") {
                try {
                    if(args.Length!=2 || !Engine.IsPackage(args[1])) throw new ArgumentException("Повреждён ярлык. Создайте его заново из библиотеки OrbitDroid.");
                    Taskbar.SetCurrentProcessExplicitAppUserModelID(Taskbar.Id(args[1]));
                    new Engine().DirectLaunch(args[1]);
                    EnsureTray();
                    return 0;
                } catch(Exception ex){
                    Runtime.Log(ex.ToString());
                    MessageBox.Show(ex.Message,"OrbitDroid",MessageBoxButton.OK,MessageBoxImage.Warning);
                    return 1;
                }
            }
            bool hidden=args.Length==1 && args[0]=="--tray";
            using(var mutex=new Mutex(false,Instance)) {
                bool acquired=false;
                try {
                    try {acquired=mutex.WaitOne(0);} catch(AbandonedMutexException){acquired=true;}
                    if(!acquired) {
                        if(hidden)return 0;
                        if(!ShowExisting()) {
                            foreach(var p in Process.GetProcessesByName("OrbitDroid")) using(p) {
                                if(p.MainWindowTitle=="OrbitDroid") {Engine.Activate(p.MainWindowHandle);break;}
                            }
                        }
                        if(args.Length>0)MessageBox.Show("Перетащите APK в открытое окно библиотеки.","OrbitDroid");
                        return 0;
                    }
                    Taskbar.SetCurrentProcessExplicitAppUserModelID(Taskbar.Id(null));
                    var wpf=new Application();
                    var app=new App(!hidden && args.Length>0?args[0]:null);
                    return app.RunLibrary(wpf,hidden);
                } catch(Exception ex){Runtime.Log(ex.ToString());MessageBox.Show(ex.Message,"OrbitDroid",MessageBoxButton.OK,MessageBoxImage.Error);return 1;}
                finally{if(acquired)mutex.ReleaseMutex();}
            }
        }
    }
}
