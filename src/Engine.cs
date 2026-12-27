using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OrbitDroid {
    public sealed class Entry {
        public string Package, Name, Icon;
        public bool SystemApp;
    }

    public sealed class Engine {
        const string Target = "-P 5049 -s emulator-5578 ";
        public const string Play = "com.android.vending";
        static readonly string Cache = Path.Combine(Runtime.Root,"library.tsv");
        public static long LibraryStamp { get {return File.GetLastWriteTimeUtc(Cache).Ticks;} }
        public int MenuErrors { get; private set; }
        public string DesktopNotice { get; private set; }
        const string Launchers="cmd package query-activities --components -a android.intent.action.MAIN -c android.intent.category.LAUNCHER";
        public static readonly string Graphics = Path.Combine(Runtime.Root,"software-graphics");
        static readonly Dictionary<string,string> Labels = new Dictionary<string,string> {
            {"com.android.camera2","Камера"},{"com.android.chrome","Chrome"},{"com.android.settings","Настройки"},
            {Play,"Google Play"},{"com.google.android.apps.docs","Диск"},{"com.google.android.apps.maps","Карты"},
            {"com.google.android.apps.messaging","Сообщения"},{"com.google.android.apps.photos","Фото"},
            {"com.google.android.apps.youtube.music","YouTube Music"},{"com.google.android.calendar","Календарь"},
            {"com.google.android.contacts","Контакты"},{"com.google.android.deskclock","Часы"},
            {"com.google.android.dialer","Телефон"},{"com.google.android.gm","Gmail"},{"com.google.android.youtube","YouTube"},
            {"com.google.android.apps.safetyhub","Безопасность"},{"com.google.android.documentsui","Файлы"},
            {"com.google.android.googlequicksearchbox","Google"}
        };
        public static bool IsPackage(string id) {
            return id!=null && id.Length<=255 && Regex.IsMatch(id,@"\A[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+\z");
        }
        internal static ProcessStartInfo Info(string program,string args) {
            var psi = new ProcessStartInfo(program,args) {
                WorkingDirectory=Path.GetDirectoryName(program),UseShellExecute=false,CreateNoWindow=true
            };
            var env=psi.EnvironmentVariables;
            env["ANDROID_HOME"]=env["ANDROID_SDK_ROOT"]=Runtime.Sdk;
            env["ANDROID_USER_HOME"]=env["ANDROID_EMULATOR_HOME"]=Runtime.Home;
            env["ANDROID_AVD_HOME"]=Runtime.Avd;
            env["ANDROID_ADB_SERVER_PORT"]="5049";
            env.Remove("ADB_SERVER_SOCKET"); env.Remove("ANDROID_ADB_SERVER_ADDRESS");
            env.Remove("ANDROID_SERIAL");
            return psi;
        }
        static string Exec(string exe,string args,int timeout,CancellationToken cancel,bool allowFail) {
            var info=Info(exe,args);
            info.RedirectStandardOutput=info.RedirectStandardError=true;
            info.StandardOutputEncoding=info.StandardErrorEncoding=Encoding.UTF8;
            cancel.ThrowIfCancellationRequested();
            using(var proc=Process.Start(info)) {
                var output=proc.StandardOutput.ReadToEndAsync();
                var error=proc.StandardError.ReadToEndAsync();
                var clock=Stopwatch.StartNew();
                while(!proc.WaitForExit(150)) {
                    if(cancel.IsCancellationRequested || clock.ElapsedMilliseconds>timeout) {
                        try { proc.Kill(); } catch(InvalidOperationException) {}
                        cancel.ThrowIfCancellationRequested();
                        throw new TimeoutException("Android не ответил вовремя. Повторите операцию.");
                    }
                }
                if (!Task.WaitAll(new Task[] { output,error },4000)) throw new TimeoutException("Не получен ответ от Android.");
                var result=output.Result.Trim();
                if (proc.ExitCode!=0 && !allowFail) {
                    var failure=(result+"\n"+error.Result).Trim();
                    Runtime.Log(failure);
                    throw new Exception(Explain(failure));
                }
                return result;
            }
        }
        static string Explain(string error) {
            if(error.Contains("NO_MATCHING_ABIS")) return "APK не поддерживает x86-64 или ARM64. Выберите совместимую версию.";
            if(error.Contains("UPDATE_INCOMPATIBLE")) return "Подпись APK отличается от установленной версии. Обновление отменено.";
            if(error.Contains("VERSION_DOWNGRADE")) return "На устройстве уже есть более новая версия приложения.";
            if(error.Contains("INSUFFICIENT_STORAGE")) return "В виртуальном устройстве недостаточно места.";
            if(error.Contains("OLDER_SDK")) return "Приложению нужна более новая версия Android.";
            if(error.Contains("DEPRECATED_SDK_VERSION")) return "Этот APK слишком старый для Android 15.";
            if(error.Contains("MISSING_SPLIT")) return "Для установки нужен полный APK. Выбран только один из компонентов приложения.";
            if(error.Contains("INVALID_APK") || error.Contains("PARSE_FAILED")) return "Android отклонил APK. Проверьте целостность файла и подпись.";
            if(error.Contains("offline") || error.Contains("not found")) return "Нет связи с виртуальным устройством. Запустите Android ещё раз.";
            return error.Length==0 ? "Не удалось выполнить команду Android." : error.Substring(0,Math.Min(420,error.Length));
        }
        public string Command(string args,int timeout=15000,CancellationToken token=default(CancellationToken),bool optional=false) {
            return Exec(Runtime.Adb,Target+args,timeout,token,optional);
        }
        public static bool PortOpen() {
            return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e=>e.Port==5578 || e.Port==5579);
        }
        public bool IsOurs() {
            if(!Runtime.Installed || !PortOpen()) return false;
            try { return Command("shell getprop ro.boot.qemu.avd_name",5000,CancellationToken.None,true)==Runtime.Id; }
            catch(TimeoutException) { return false; }
        }
        public bool Ready() {
            return IsOurs() && Command("shell getprop sys.boot_completed",5000,CancellationToken.None,true)=="1";
        }
        void RequireDevice() {
            if(!IsOurs()) throw new InvalidOperationException("Нет связи с устройством OrbitDroid. Другие устройства не затронуты.");
        }
        static void Exclusive(CancellationToken token, Action operation) {
            using(var gate=new Mutex(false,@"Local\OrbitDroid-Device-35")) {
                var elapsed=Stopwatch.StartNew();
                try {
                    while(!gate.WaitOne(200)) {
                        token.ThrowIfCancellationRequested();
                        if(elapsed.Elapsed.TotalMinutes>5) throw new TimeoutException("Android занят. Повторите запуск позже.");
                    }
                } catch(AbandonedMutexException) {}
                try {token.ThrowIfCancellationRequested();operation();}
                finally {gate.ReleaseMutex();}
            }
        }
        public void Start(Report progress,CancellationToken token) {
            Exclusive(token,()=>StartCore(progress,token));
            StartMenu.EnsureWatching();
        }
        public void DirectLaunch(string package) {
            if(!IsPackage(package))throw new ArgumentException("Неверное имя пакета Android.");
            if(!Runtime.Installed)throw new InvalidOperationException("Сначала откройте OrbitDroid и установите Android.");
            Exclusive(CancellationToken.None,()=>{
                StartCore((m,f)=>{},CancellationToken.None);
                StartMenu.EnsureWatching();
                LaunchCore(package);
            });
        }
        void StartCore(Report progress, CancellationToken token) {
            Runtime.Configure();
            progress("Подключение к Android…",-1);
            if(Ready()) return;
            token.ThrowIfCancellationRequested();
            Process emulator=null;
            if(!PortOpen()) {
                var accel=Exec(Runtime.Emulator,"-accel-check",15000,token,true);
                if (!Regex.IsMatch(accel,@"(?m)^\s*0\s*$") && !accel.Contains("is installed and usable")) {
                    Runtime.Log(accel);
                    throw new Exception("Недоступно ускорение. Включите виртуализацию в UEFI и «Платформу низкоуровневой оболочки Windows» (Windows Hypervisor Platform) в компонентах Windows. Затем перезагрузите компьютер.");
                }
                Exec(Runtime.Adb,"-P 5049 start-server",15000,token,false);
                string gpu=File.Exists(Graphics) ? "software" : "auto";
                var info=Info(Runtime.Emulator,"-avd "+Runtime.Id+" -port 5578 -no-window -no-boot-anim -no-metrics -gpu "+gpu);
                Runtime.Log("Старт Android, графика "+gpu);
                emulator=Process.Start(info);
            }
            var clock=Stopwatch.StartNew();
            try {
                while(clock.Elapsed.TotalMinutes<4) {
                    token.ThrowIfCancellationRequested();
                    if(emulator!=null && emulator.HasExited && !PortOpen())
                        throw new Exception("Окно Android закрылось при загрузке. Закройте другие копии OrbitDroid или переключите режим графики в параметрах.");
                    var owner=Command("shell getprop ro.boot.qemu.avd_name",5000,token,true);
                    if(owner.Length>0 && owner!=Runtime.Id) throw new Exception("Порт 5578 занят другим эмулятором. Закройте его и повторите запуск.");
                    if(owner==Runtime.Id && Command("shell getprop sys.boot_completed",5000,token,true)=="1" &&
                        Command("shell pm path com.android.settings",10000,token,true).StartsWith("package:")) return;
                    if(owner.Length==0 && emulator==null && clock.Elapsed.TotalSeconds>25)
                        throw new Exception("Порты 5578–5579 заняты. Дождитесь выключения другого эмулятора и повторите попытку.");
                    progress("Android загружается   •   "+(int)clock.Elapsed.TotalSeconds+" с",-1);
                    token.WaitHandle.WaitOne(1200);
                }
                throw new TimeoutException("Android не загрузился за 4 минуты. Попробуйте программную графику в параметрах.");
            } finally { if(emulator!=null) emulator.Dispose(); }
        }
        public void Stop(Report progress) {
            Exclusive(CancellationToken.None,()=>StopCore(progress));
        }
        void StopCore(Report progress) {
            RequireDevice();
            progress("Завершение работы Android…",-1);
            AppWindows.CloseAll();
            Command("emu kill",20000);
            var timer=Stopwatch.StartNew();
            while(PortOpen() && timer.Elapsed.TotalSeconds<40) Thread.Sleep(400);
            if(PortOpen()) throw new Exception("Устройство всё ещё работает. Закройте окно Android после сохранения данных.");
        }
        public static void CheckApk(string file) {
            if(string.IsNullOrEmpty(file) || !File.Exists(file) || file.IndexOf('"')>=0 ||
               !string.Equals(Path.GetExtension(file),".apk",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Выберите один файл .apk. Форматы AAB, APKS и XAPK не поддерживаются.");
            try {
                using(var zip=ZipFile.OpenRead(file)) {
                    var manifest=zip.GetEntry("AndroidManifest.xml");
                    if(manifest==null || manifest.Length<8) throw new InvalidDataException();
                }
            } catch(InvalidDataException) { throw new InvalidDataException("Файл повреждён или не содержит AndroidManifest.xml."); }
        }
        public void InstallApk(string path) {
            CheckApk(path);
            RequireDevice();
            var output=Command("install -r \""+Path.GetFullPath(path)+"\"",240000);
            if(!Regex.IsMatch(output,@"(?m)^Success\s*$")) throw new Exception(Explain(output));
        }
        public void Launch(string package) {
            Exclusive(CancellationToken.None,()=>LaunchCore(package));
        }
        void LaunchCore(string package) {
            if(!IsPackage(package)) throw new InvalidDataException("Неверное имя пакета Android.");
            RequireDevice();
            Command("shell input keyevent KEYCODE_WAKEUP",5000,CancellationToken.None,true);
            const string filter=" -a android.intent.action.MAIN -c android.intent.category.LAUNCHER";
            var matches=Command("shell cmd package query-activities --components"+filter+" -p "+package);
            var component=matches.Split('\n').Select(a=>a.Trim()).OrderBy(a=>a.EndsWith(".VoiceSearchActivity")).FirstOrDefault(a=>
                a.StartsWith(package+"/",StringComparison.Ordinal) &&
                Regex.IsMatch(a,@"\A[A-Za-z0-9._]+/[A-Za-z0-9_.$]+\z"));
            if(component==null) throw new Exception("Приложение не найдено. Откройте OrbitDroid и нажмите F5. Если приложение удалено, установите его заново или удалите ярлык.");
            var app=Cached().FirstOrDefault(a=>a.Package==package) ?? Library().FirstOrDefault(a=>a.Package==package);
            if(app==null)app=new Entry {Name=package,Package=package};
            AppWindows.Open(this,app,component);
        }
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int action);
        public static void Activate(IntPtr window) {
            if(window==IntPtr.Zero)return;
            if(IsIconic(window)) ShowWindowAsync(window,9);
            SetForegroundWindow(window);
        }
        static List<Entry> Parse(string rows) {
            var apps=new List<Entry>();
            foreach(var line in rows.Split('\n')) {
                string[] s=line.TrimEnd('\r').Split('\t');
                if(s.Length!=5 || s[0]!="APP" || !IsPackage(s[1])) continue;
                try {
                    string label=Runtime.Utf.GetString(Convert.FromBase64String(s[3]));
                    label=Regex.Replace(label,@"[\p{C}\s]+"," ").Trim();
                    if(label.Length==0) label=s[1];
                    if(Labels.ContainsKey(s[1])) label=Labels[s[1]];
                    apps.Add(new Entry{Package=s[1],Name=label,Icon=s[4],SystemApp=s[2]=="1"});
                } catch(FormatException) {}
            }
            return apps;
        }
        public static List<Entry> Cached() {
            try { if(File.Exists(Cache)) return Parse(File.ReadAllText(Cache,Runtime.Utf)); } catch(IOException) {}
            return new List<Entry>();
        }
        static HashSet<string> Packages(string rows) {
            return new HashSet<string>(rows.Split('\n').Where(l=>l.Contains("/"))
                .Select(l=>l.Split('/')[0].Trim()).Where(IsPackage));
        }
        // A single read-only adb round trip. Only compare versions of launchable packages.
        internal string MenuSnapshot() {
            var data=Command("shell \"getprop ro.boot.qemu.avd_name && getprop sys.boot_completed && "+
                Launchers+" && echo VERSIONS && cmd package list packages -f --show-versioncode --user 0 && echo END\"");
            return SnapshotSignature(data);
        }
        internal static string SnapshotSignature(string data) {
            data=data.Replace("\r","");
            if(!data.StartsWith(Runtime.Id+"\n1\n") || !data.EndsWith("\nEND"))return null;
            int cut=data.IndexOf("\nVERSIONS\n",StringComparison.Ordinal);
            if(cut<0)return null;
            var packages=Packages(data.Substring(0,cut));
            if(!packages.Contains("com.android.settings"))return null;
            var versions=new List<string>();
            foreach(var line in data.Substring(cut).Split('\n')) {
                int start=line.LastIndexOf('=')+1;
                int end=line.LastIndexOf(" versionCode:",StringComparison.Ordinal);
                if(start>0 && end>start && packages.Contains(line.Substring(start,end-start)))versions.Add(line);
            }
            return String.Join("\n",packages.Concat(versions).OrderBy(x=>x,StringComparer.Ordinal));
        }
        public List<Entry> Library() {
            List<Entry> result=null;
            Exclusive(CancellationToken.None,()=>result=ReadLibrary());
            return result;
        }
        List<Entry> ReadLibrary() {
            RequireDevice();
            string rows="";
            var before=Cached().ToDictionary(a=>a.Package);
            bool complete=false;
            try {
                string local=Path.Combine(Runtime.Root,"index.jar");
                using(var res=Assembly.GetExecutingAssembly().GetManifestResourceStream("index.jar"))
                using(var file=File.Create(local)) res.CopyTo(file);
                string remote="/data/local/tmp/orbit-"+Guid.NewGuid().ToString("N")+".jar";
                try {
                    Command("push \""+local+"\" "+remote);
                    Command("shell chmod 444 "+remote);
                    rows=Command("shell CLASSPATH="+remote+" app_process /system/bin dev.orbitdroid.Index",20000);
                    if(!rows.EndsWith("END") || !rows.StartsWith("APP\t")) throw new Exception("Нет данных каталога");
                    complete=true;
                } finally { Command("shell rm -f "+remote,5000,CancellationToken.None,true); }
            } catch(Exception ex) {
                Runtime.Log("Упрощённый список: "+ex.Message);
                RequireDevice();
                var third=new HashSet<string>(Command("shell pm list packages -3").Split('\n').Select(x=>x.Trim()));
                complete=false;
                rows=String.Join("\n",Packages(Command("shell "+Launchers)).Select(pkg=>{
                    Entry old;
                    if(!before.TryGetValue(pkg,out old))old=new Entry{Package=pkg,Name=pkg};
                    return "APP\t"+pkg+"\t"+(third.Contains("package:"+pkg)?"0":"1")+"\t"+
                        Convert.ToBase64String(Runtime.Utf.GetBytes(old.Name))+"\t"+old.Icon;
                }));
            }
            var entries=Parse(rows);
            if(entries.Count==0) throw new Exception("Пустой ответ Android. Обновите библиотеку после загрузки устройства.");
            bool authoritative=false;
            if(complete && entries.Any(a=>a.Package=="com.android.settings")) {
                var packages=Packages(Command("shell "+Launchers));
                authoritative=packages.SetEquals(entries.Select(a=>a.Package));
            }
            if(!File.Exists(Cache) || File.ReadAllText(Cache,Runtime.Utf)!=rows) {
                File.WriteAllText(Cache+".tmp",rows,Runtime.Utf);
                if(File.Exists(Cache)) File.Replace(Cache+".tmp",Cache,null); else File.Move(Cache+".tmp",Cache);
            }
            MenuErrors=Shortcuts.SyncStart(entries,authoritative);
            DesktopNotice=Shortcuts.AddNewDesktopEntries(entries.Where(a=>!a.SystemApp && !before.ContainsKey(a.Package)).ToList());
            return entries;
        }
    }
}
