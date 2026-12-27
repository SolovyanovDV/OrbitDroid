using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace OrbitDroid {
    public static class AppWindows {
        const string Release="scrcpy-win64-v5.2";
        const string Checksum="F5F70ED1F7FA09577F1B6D79743623BFD52F325C5E4D3C37EEC6771D8234E0FA";
        const string Url="https://github.com/Genymobile/scrcpy/releases/download/v5.2/"+Release+".zip";
        static readonly string Folder=Path.Combine(Runtime.Root,Release);
        static readonly string Client=Path.Combine(Folder,"scrcpy.exe");
        public static bool Installed {
            get { return File.Exists(Client) && File.Exists(Path.Combine(Folder,"scrcpy-server")) && File.Exists(Path.Combine(Folder,".orbit-"+Checksum)); }
        }
        public static void Install(string localArchive) {
            if(Installed)return;
            Directory.CreateDirectory(Runtime.Root);
            string staging=Path.Combine(Runtime.Root,"window-setup-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try {
                string zip=localArchive??Path.Combine(staging,Release+".zip");
                if(localArchive==null) {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    var req=(HttpWebRequest)WebRequest.Create(Url);
                    req.UserAgent="OrbitDroid/1.2";
                    req.Timeout=60000;req.ReadWriteTimeout=60000;
                    using(var response=req.GetResponse())
                    using(var input=response.GetResponseStream())
                    using(var output=File.Create(zip)) {
                        if(response.ResponseUri.Scheme!="https")throw new InvalidDataException("Требуется HTTPS.");
                        var buf=new byte[131072];int read;
                        while((read=input.Read(buf,0,buf.Length))>0) {
                            if(output.Length+read>11573683) throw new InvalidDataException("Неверный размер архива scrcpy.");
                            output.Write(buf,0,read);
                        }
                    }
                }
                using(var stream=File.OpenRead(zip))
                using(var sha=SHA256.Create()) {
                    if(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")!=Checksum)
                        throw new InvalidDataException("Не совпала контрольная сумма scrcpy. Установка остановлена.");
                    ZipFile.ExtractToDirectory(zip,staging);
                }
                var extracted=Path.Combine(staging,Release);
                if(!File.Exists(Path.Combine(extracted,"scrcpy.exe")) || !File.Exists(Path.Combine(extracted,"scrcpy-server")))
                    throw new InvalidDataException("Неполная сборка scrcpy.");
                File.WriteAllText(Path.Combine(extracted,".orbit-"+Checksum),Url,Runtime.Utf);
                if(!Installed)Directory.Move(extracted,Folder);
                Runtime.Log("scrcpy 5.2 установлен.");
            } catch(WebException ex) {
                throw new IOException("Не удалось скачать scrcpy с GitHub. Проверьте соединение и повторите запуск.",ex);
            } finally { if(Directory.Exists(staging))Directory.Delete(staging,true); }
        }
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left,Top,Right,Bottom; }
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action,uint param,out Rect rect,uint flags);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();
        static string SizeArgs(int count) {
            Rect area;
            if(!SystemParametersInfo(0x0030,0,out area,0)) return " --new-display=500x700/184";
            double scale=Math.Max(1.0,Math.Min(2.5,GetDpiForSystem()/96.0));
            int width=area.Right-area.Left, height=area.Bottom-area.Top;
            int w=Math.Max(320,Math.Min(width/2-24,(int)(512*scale)))&~7;
            int h=Math.Max(360,Math.Min(height-(int)(88*scale),(int)(760*scale)))&~7;
            int dpi=(int)Math.Max(136,Math.Min(184*scale,Math.Min(w*160.0/385,h*160.0/552)));
            int x=area.Left+Math.Max(8,(width-2*w-20)/2)+(count%2)*(w+20);
            int y=area.Top+Math.Max(34,(height-h+26)/2);
            x=Math.Min(area.Right-w-8,x+((count/2)%4)*28);
            y=Math.Min(area.Bottom-h-8,y+((count/2)%4)*18);
            return " --new-display="+w+"x"+h+"/"+dpi+" --window-x="+x+" --window-y="+y;
        }
        static List<Process> Windows() {
            var result=new List<Process>();
            foreach(var p in Process.GetProcessesByName("scrcpy")) {
                try {
                    if(p.MainWindowHandle!=IntPtr.Zero && p.MainModule.FileName.Equals(Client,StringComparison.OrdinalIgnoreCase)) {
                        result.Add(p);
                        continue;
                    }
                } catch(InvalidOperationException){} catch(System.ComponentModel.Win32Exception){}
                p.Dispose();
            }
            return result;
        }
        public static void CloseAll() {
            var windows=Windows();
            foreach(var p in windows) try {p.CloseMainWindow();}catch(InvalidOperationException){}
            foreach(var p in windows) using(p) {try {p.WaitForExit(1500);}catch(InvalidOperationException){}}
        }
        static int Display(string list,string key) {
            var match=Regex.Match(list,@"(?m)^Display id (\d+): DisplayInfo\{"""+Regex.Escape(key)+@""",");
            return match.Success ? Int32.Parse(match.Groups[1].Value):-1;
        }
        static bool Content(string tasks,int display) {
            bool correct=false;
            foreach(string line in tasks.Split('\n')) {
                if(line.StartsWith("RootTask ")) correct=line.Contains(" displayId="+display+" ");
                else if(correct && line.Contains("taskId=") && line.Contains("visible=true")) return true;
            }
            return false;
        }
        static void BringBack(Engine device,int display,string component) {
            if(display<=0)throw new IOException("Экран приложения закрылся. Откройте приложение ещё раз.");
            string result=device.Command("shell am start -W --display "+display+" -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -f 0x10200000 -n '"+component+"'",30000);
            if(result.Contains("Error:") || result.Contains("Exception"))throw new IOException("Android не разрешил запуск на отдельном экране.");
        }
        static string SaveIcon(Entry app,string host,string dir) {
            string icon=host;
            if(!String.IsNullOrEmpty(app.Icon)) {
                Directory.CreateDirectory(dir);
                string png=Path.Combine(dir,"scrcpy.png");
                var bytes=Convert.FromBase64String(app.Icon);
                if(!File.Exists(png) || !bytes.SequenceEqual(File.ReadAllBytes(png)))File.WriteAllBytes(png,bytes);
            }
            Action prepare=()=>{
                try {
                    icon=Shortcuts.Icon(app,host);
                    Shortcuts.Register(app);
                } catch(Exception ex) { Runtime.Log("Меню Пуск: "+ex.Message); }
            };
            if(Thread.CurrentThread.GetApartmentState()==ApartmentState.STA)prepare();
            else {
                var thread=new Thread(()=>prepare());
                thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
            }
            return icon;
        }
        public static void Open(Engine device,Entry app,string component) {
            Install(null);
            var key=Taskbar.Id(app.Package);
            var windows=Windows();
            try {
                foreach(var current in windows) {
                    var hwnd=current.MainWindowHandle;
                    if(hwnd==IntPtr.Zero || Taskbar.Read(hwnd)!=key)continue;
                    var display=Display(device.Command("shell cmd display get-displays"),key);
                    if(display<1)continue;
                    if(!Content(device.Command("shell cmd activity stack list"),display))BringBack(device,display,component);
                    Engine.Activate(hwnd);
                    return;
                }
            } finally { foreach(var current in windows)current.Dispose(); }

            string title=Shortcuts.Clean(app.Name),host=AppTarget.Ensure(app.Package);
            var dir=Path.Combine(Runtime.Root,"icons",key);
            var icon=SaveIcon(app,host,dir);
            string args="--serial=emulator-5578 --flex-display --no-vd-system-decorations --no-audio --no-clipboard-autosync"+
                " --no-terminal-title --keep-active --max-fps=60 --video-bit-rate=8M --vd-name="+key+
                " --window-title=\""+title+"\" --start-app="+app.Package+SizeArgs(windows.Count);
            var psi=Engine.Info(Client,args);
            psi.EnvironmentVariables["ADB"]=Runtime.Adb;
            psi.EnvironmentVariables["SCRCPY_SERVER_PATH"]=Path.Combine(Folder,"scrcpy-server");
            psi.EnvironmentVariables["SCRCPY_ICON_DIR"]=File.Exists(Path.Combine(dir,"scrcpy.png"))?dir:Folder;
            psi.EnvironmentVariables["SDL_APP_ID"]=key;
            psi.EnvironmentVariables["SDL_APP_NAME"]=title;
            using(var client=Process.Start(psi)) {
                int display=-1;var timer=Stopwatch.StartNew();
                bool stamped=false, retried=false;
                try {
                    while(timer.Elapsed.TotalSeconds<22) {
                        Thread.Sleep(210);
                        client.Refresh();
                        if(client.HasExited) throw new Exception("Окно приложения закрылось при запуске. Попробуйте перезапустить Android.");
                        if(display<1) display=Display(device.Command("shell cmd display get-displays"),key);
                        var hwnd=client.MainWindowHandle;
                        if(hwnd!=IntPtr.Zero && !stamped) {
                            Taskbar.Stamp(hwnd,app.Package,title,host,icon);
                            stamped=true;
                        }
                        if(display>0 && stamped && Content(device.Command("shell cmd activity stack list"),display)) {
                            Engine.Activate(hwnd);
                            WatchIfNeeded(Shortcuts.Host());
                            return;
                        }
                        if(display>0 && !retried && timer.Elapsed.TotalSeconds>5) {
                            retried=true; BringBack(device,display,component);
                        }
                    }
                    throw new Exception("Приложение «"+title+"» не открылось на отдельном экране. Некоторые приложения ограничивают запуск на дополнительных дисплеях.");
                } catch {
                    try {if(!client.HasExited)client.CloseMainWindow();}catch(InvalidOperationException){}
                    throw;
                }
            }
        }

        // Closing the final activity with Android's Back command should also close its empty window.
        static void WatchIfNeeded(string host) {
            try {
                using(var process=Process.Start(new ProcessStartInfo(host,"--watch-windows"){UseShellExecute=false,CreateNoWindow=true})) {}
            } catch(Exception ex) {Runtime.Log(ex.Message);}
        }
        public static void Watch() {
            bool created;
            using(var guard=new Mutex(true,@"Local\OrbitDroid-WindowMonitor",out created)) {
                if(!created)return;
                var device=new Engine();
                var empty=new Dictionary<int,int>();
                try {
                    while(true) {
                        Thread.Sleep(2200);
                        var clients=Windows();
                        try {
                            if(clients.Count==0 || !device.IsOurs())return;
                            string screens=device.Command("shell cmd display get-displays");
                            string tasks=device.Command("shell cmd activity stack list");
                            if(!tasks.Contains("RootTask "))continue;
                            foreach(var client in clients) {
                                try {
                                    var key=Taskbar.Read(client.MainWindowHandle);
                                    if(!key.StartsWith("OrbitDroid.Android."))continue;
                                    int screen=Display(screens,key);
                                    if(screen<1 || Content(tasks,screen)) {empty.Remove(client.Id);continue;}
                                    int n;empty.TryGetValue(client.Id,out n);empty[client.Id]=n+1;
                                    if(n>=1)client.CloseMainWindow();
                                } catch(Exception) {}
                            }
                        } finally {foreach(var p in clients)p.Dispose();}
                    }
                } catch(Exception ex) {Runtime.Log("Монитор окон: "+ex.Message);}
                finally {guard.ReleaseMutex();}
            }
        }
    }
}
