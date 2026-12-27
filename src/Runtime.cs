using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace OrbitDroid {
    public delegate void Report(string message, double progress);
    public static class Runtime {
        public const string Id = "OrbitDroid_35";
        public static readonly string Root = Deployment.DataRoot();
        public static readonly string Sdk = Path.Combine(Root,"sdk"), Home = Path.Combine(Root,"home"), Avd = Path.Combine(Home,"avd");
        public static readonly string Emulator = Path.Combine(Sdk,@"emulator\emulator.exe"), Adb = Path.Combine(Sdk,@"platform-tools\adb.exe");
        const string Image = @"system-images\android-35\google_apis_playstore\x86_64";
        public static readonly Encoding Utf = new UTF8Encoding(false);
        public static readonly string LogFile = Path.Combine(Root,"orbit.log");
        static readonly object Sync = new object();
        public static void Log(string text) {
            try { lock (Sync) {
                Directory.CreateDirectory(Root);
                if(File.Exists(LogFile) && new FileInfo(LogFile).Length>2000000) File.Copy(LogFile,LogFile+".prev",true);
                using(var output = new StreamWriter(LogFile, !File.Exists(LogFile) || new FileInfo(LogFile).Length<=2000000,Utf))
                    output.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" "+text);
            } } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }
        sealed class Part {
            public string Title, Url, Hash, Target, Check;
            public long Size;
            public Part(string name,string path,long size,string hash,string folder,string marker) {
                Title=name; Url=path; Size=size; Hash=hash; Target=folder; Check=marker;
            }
            public bool Ready {
                get {
                    string dir=Path.Combine(Sdk,Target);
                    return File.Exists(Path.Combine(dir,Check)) && File.Exists(Path.Combine(dir,".orbit-"+Hash));
                }
            }
        }
        static readonly Part[] Parts = {
            new Part("Инструменты Android","platform-tools_r37.0.3-win.zip",8188601,"89D108360A3BF2924D3BEA837239EDACCC22FD6FF5BEFD3787C4348A9FE4F09D","platform-tools","adb.exe"),
            new Part("Эмулятор Google","emulator-windows_x64-16970787.zip",456613348,"D069EAB462EA1DA4A18E21B0887C4F95EA240FFBA26A1760DB056A6F1B0C0338","emulator","emulator.exe"),
            new Part("Android 15 с Google Play","sys-img/google_apis_playstore/x86_64-35_r09.zip",1762061559,"1FB5E5FD1C4B1B54BFE5558F6F361D6C10E13786ACFF630153E0542DF356DFE6",Image,"system.img")
        };
        public static bool Installed {
            get { return Array.TrueForAll(Parts,p=>p.Ready); }
        }
        public static void Install(Report report, CancellationToken token, string offlineCache) {
            if(!Environment.Is64BitOperatingSystem || Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE")!="AMD64")
                throw new Exception("Требуется 64-разрядная Windows на процессоре Intel или AMD.");
            Directory.CreateDirectory(Sdk);
            if (!Installed && new DriveInfo(Path.GetPathRoot(Sdk)).AvailableFreeSpace < 14L*1024*1024*1024)
                throw new Exception("Для установки освободите не менее 14 ГБ на диске "+Path.GetPathRoot(Sdk));
            string cache=offlineCache ?? Path.Combine(Root,"downloads");
            Directory.CreateDirectory(cache);
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            for(int i=0;i<Parts.Length;i++) {
                token.ThrowIfCancellationRequested();
                Part part=Parts[i];
                if(part.Ready) continue;
                string path=Path.Combine(cache,Path.GetFileName(part.Url));
                Report step=(msg,frac)=>report(msg, (i+frac)/Parts.Length);
                if (offlineCache==null) Download(part,path,step,token);
                step("Проверка • "+part.Title,0.72);
                string digest;
                using(var algo=SHA256.Create())
                using(var file=File.OpenRead(path)) digest=BitConverter.ToString(algo.ComputeHash(file)).Replace("-","");
                if(!digest.Equals(part.Hash,StringComparison.OrdinalIgnoreCase)) {
                    if(offlineCache==null) File.Delete(path);
                    throw new Exception("Не совпала контрольная сумма SHA-256. Повторите загрузку компонента «"+part.Title+"».");
                }
                Unpack(part,path,step,token);
                if(offlineCache==null) File.Delete(path);
                Log("Установлен компонент "+part.Title);
            }
            Configure();
            report("Среда Android установлена",1);
        }
        static void Download(Part part,string path,Report progress,CancellationToken token) {
            if(File.Exists(path) && new FileInfo(path).Length>part.Size) File.Delete(path);
            using(var target=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.Read)) {
                byte[] buf=new byte[256*1024];
                int failures=0;
                while(target.Position<part.Size) {
                    token.ThrowIfCancellationRequested();
                    long start=target.Position, end=Math.Min(start+32L*1024*1024,part.Size)-1;
                    var req=(HttpWebRequest)WebRequest.Create("https://dl.google.com/android/repository/"+part.Url);
                    req.AddRange(start,end);
                    req.Timeout=60000; req.ReadWriteTimeout=60000;
                    progress(part.Title+"   •   "+(start/1000000)+" / "+(part.Size/1000000)+" МБ",0.7*start/part.Size);
                    try {
                        using(token.Register(req.Abort))
                        using(var response=(HttpWebResponse)req.GetResponse()) {
                            if(response.ResponseUri.Scheme!="https") throw new InvalidDataException("Для загрузки требуется HTTPS.");
                            if(response.StatusCode==HttpStatusCode.PartialContent) {
                                if(response.Headers["Content-Range"]!="bytes "+start+"-"+end+"/"+part.Size)
                                    throw new InvalidDataException("Сервер вернул неожиданный диапазон данных.");
                            } else if (start==0 && response.StatusCode==HttpStatusCode.OK) end=part.Size-1;
                            else throw new InvalidDataException("Сервер не поддерживает продолжение загрузки.");
                            using(var input=response.GetResponseStream()) {
                                while(target.Position<=end) {
                                    token.ThrowIfCancellationRequested();
                                    int n=input.Read(buf,0,(int)Math.Min(end-target.Position+1,buf.Length));
                                    if(n==0) throw new EndOfStreamException();
                                    target.Write(buf,0,n);
                                    if(target.Position/1048576!=(target.Position-n)/1048576)
                                        progress(part.Title+"   •   "+(target.Position/1000000)+" / "+(part.Size/1000000)+" МБ",0.7*target.Position/part.Size);
                                }
                            }
                        }
                        failures=0;
                    } catch(Exception ex) {
                        token.ThrowIfCancellationRequested();
                        if(!(ex is IOException || ex is WebException) || ++failures>3) throw;
                        token.WaitHandle.WaitOne(1200*failures);
                    }
                }
            }
        }
        static void Unpack(Part part,string path,Report report,CancellationToken token) {
            string dest=Path.Combine(Sdk,part.Target), staging=Path.Combine(Sdk,"stage-"+Guid.NewGuid().ToString("N"));
            string prefix=Path.GetFileName(dest)+"/";
            Directory.CreateDirectory(staging);
            try {
                using(var zip=ZipFile.OpenRead(path)) {
                    long total=0, size=0;
                    foreach(var entry in zip.Entries) total+=entry.Length;
                    var time=Stopwatch.StartNew();
                    var buf=new byte[524288];
                    foreach(var entry in zip.Entries) {
                        token.ThrowIfCancellationRequested();
                        if(entry.FullName.EndsWith("/")) continue;
                        if(!entry.FullName.StartsWith(prefix,StringComparison.Ordinal)) throw new InvalidDataException("Неверная структура архива.");
                        string name=Path.GetFullPath(Path.Combine(staging,entry.FullName.Substring(prefix.Length)));
                        if(!name.StartsWith(staging+"\\",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                        Directory.CreateDirectory(Path.GetDirectoryName(name));
                        using(var input=entry.Open())
                        using(var file=new FileStream(name,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                            int n;
                            while((n=input.Read(buf,0,buf.Length))>0) {
                                token.ThrowIfCancellationRequested();
                                file.Write(buf,0,n); size+=n;
                                if(time.ElapsedMilliseconds>180) { report("Распаковка • "+part.Title,0.73+0.27*size/total); time.Restart(); }
                            }
                        }
                    }
                }
                if(!File.Exists(Path.Combine(staging,part.Check))) throw new InvalidDataException("Неполный архив Android.");
                File.WriteAllText(Path.Combine(staging,".orbit-"+part.Hash),part.Title,Utf);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                if(Directory.Exists(dest)) throw new IOException("Папка компонента уже существует и отличается от ожидаемой. Ваши данные сохранены. Путь — "+dest);
                Directory.Move(staging,dest);
            } finally { if(Directory.Exists(staging)) Directory.Delete(staging,true); }
        }
        public static void Configure() {
            string vm=Path.Combine(Avd,Id+".avd");
            Directory.CreateDirectory(vm);
            string ini=Path.Combine(Avd,Id+".ini");
            if(!File.Exists(ini)) File.WriteAllText(ini,"avd.ini.encoding=UTF-8\npath="+vm+"\npath.rel=avd\\"+Id+".avd\ntarget=android-35\n",Utf);
            string config=Path.Combine(vm,"config.ini");
            if(!File.Exists(config)) File.WriteAllText(config,@"AvdId=OrbitDroid_35
avd.ini.displayname=OrbitDroid
avd.ini.encoding=UTF-8
abi.type=x86_64
PlayStore.enabled=true
tag.id=google_apis_playstore
tag.display=Google Play
image.sysdir.1=system-images\android-35\google_apis_playstore\x86_64\
hw.cpu.arch=x86_64
hw.cpu.ncore=4
hw.ramSize=4096
hw.keyboard=yes
hw.gpu.enabled=yes
hw.gpu.mode=auto
hw.lcd.width=1080
hw.lcd.height=2160
hw.lcd.density=420
hw.mainKeys=no
hw.dPad=no
hw.trackBall=no
hw.camera.back=none
hw.camera.front=none
hw.audioInput=no
hw.accelerometer=yes
hw.battery=yes
hw.gps=yes
hw.sensors.orientation=yes
hw.sensors.proximity=yes
hw.device.name=pixel_5
hw.device.manufacturer=Google
showDeviceFrame=no
skin.dynamic=yes
skin.name=1080x2160
skin.path=1080x2160
disk.dataPartition.size=8G
vm.heapSize=384
runtime.network.latency=none
runtime.network.speed=full
",Utf);
        }
    }
}
