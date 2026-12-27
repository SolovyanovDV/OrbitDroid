using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace OrbitDroid {
    public static partial class Shortcuts {
        sealed class Managed {
            public string Package,Target,Icon;
        }
        static bool SamePath(string a,string b) {
            return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        }
        static string ProgramsFolder() {
            var programs=Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            if(String.IsNullOrEmpty(programs))throw new IOException("Недоступна папка программ меню «Пуск».");
            string dir=Path.Combine(programs,"OrbitDroid");
            Directory.CreateDirectory(dir);
            CheckMenu(dir);
            return dir;
        }
        static void CheckMenu(string dir) {
            if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Папка OrbitDroid в меню «Пуск» перенаправлена.");
        }
        static T LockedMenu<T>(Func<T> work) {
            using(var gate=new Mutex(false,@"Local\OrbitDroid-StartLinks")) {
                try {
                    if(!gate.WaitOne(30000))throw new IOException("Меню «Пуск» занято. Обновите список позже.");
                } catch(AbandonedMutexException) {}
                try {return work();} finally {gate.ReleaseMutex();}
            }
        }
        // Never manage a shortcut just because its file name or folder matches.
        static Managed ReadManaged(string path) {
            var link=(ILink)new ShellLink();
            try {
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return null;
                ((IPersistFile)link).Load(path,0);
                var b=new StringBuilder(1024);
                link.GetArguments(b,b.Capacity);
                const string prefix="--launch ";
                if(!b.ToString().StartsWith(prefix,StringComparison.Ordinal))return null;
                string package=b.ToString().Substring(prefix.Length);
                if(!Engine.IsPackage(package))return null;
                string id=Taskbar.Id(package);
                if(Taskbar.ReadLink(link)!=id)return null;
                b.Clear();link.GetPath(b,b.Capacity,IntPtr.Zero,4);
                string target=b.ToString(),dir=Path.GetDirectoryName(target);
                if(!SamePath(Path.GetFileName(target),id+".exe") || String.IsNullOrEmpty(dir) ||
                    !Deployment.IsBin(Path.GetDirectoryName(dir)) ||
                    !Regex.IsMatch(Path.GetFileName(dir),@"\A[0-9A-F]{16}\z"))return null;
                b.Clear();link.GetDescription(b,b.Capacity);
                const string description=" • Android 15 (OrbitDroid)";
                if(!b.ToString().EndsWith(" (Android)"+description,StringComparison.Ordinal))return null;
                string name=b.ToString().Substring(0,b.Length-description.Length);
                if(!Regex.IsMatch(Path.GetFileName(path),@"\A"+Regex.Escape(name)+@"( \([0-9]+\))?\.lnk\z"))return null;
                int index;b.Clear();link.GetIconLocation(b,b.Capacity,out index);
                return new Managed{Package=package,Target=target,Icon=b.ToString()};
            } catch(Exception) {return null;}
            finally {Marshal.FinalReleaseComObject(link);}
        }
        internal static int Reconcile(string dir,IList<Entry> apps,bool authoritative) {
            if(apps.Count==0)return 0;
            CheckMenu(dir);
            var packages=new HashSet<string>(apps.Select(a=>a.Package));
            var selected=new Dictionary<string,string>();
            int errors=0;
            foreach(var app in apps.OrderBy(e=>e.Package,StringComparer.Ordinal)) {
                try {
                    if(!Engine.IsPackage(app.Package))throw new ArgumentException("Неверное имя пакета.");
                    selected[app.Package]=WriteLink(app,dir,null,true);
                } catch(Exception ex) {
                    Runtime.Log("Пуск • "+app.Package+" • "+ex.Message);
                    errors++;
                }
            }
            // Only a complete live catalogue can retire old or duplicate entries.
            if(!authoritative || errors!=0)return errors;
            foreach(string path in Directory.GetFiles(dir,"*.lnk",SearchOption.TopDirectoryOnly)) {
                if(selected.Values.Contains(path,StringComparer.OrdinalIgnoreCase))continue;
                try {
                    var item=ReadManaged(path);
                    if(item==null || (packages.Contains(item.Package) && !selected.ContainsKey(item.Package)))continue;
                    CheckMenu(dir);
                    File.Delete(path);
                    AppTarget.Removed(path);
                } catch(Exception ex) {Runtime.Log("Обновление ярлыка в меню «Пуск» • "+ex.Message);errors++;}
            }
            return errors;
        }
        internal static int SyncStart(IList<Entry> apps,bool authoritative) {
            if(apps.Count==0)return 0;
            int result=0;
            ThreadStart run=()=>{
                try {result=LockedMenu(()=>Reconcile(ProgramsFolder(),apps,authoritative));}
                catch(Exception ex) {result=-1;Runtime.Log("Меню «Пуск» • "+ex.Message);}
            };
            if(Thread.CurrentThread.GetApartmentState()==ApartmentState.STA)run();
            else {
                var worker=new Thread(run);
                worker.SetApartmentState(ApartmentState.STA);worker.Start();worker.Join();
            }
            return result;
        }
    }

    // One monitor per interactive session. No Windows service, scheduled task or startup entry.
    internal static class StartMenu {
        const string Monitor=@"Local\OrbitDroid-StartMonitor";
        internal static void EnsureWatching() {
            try {
                Mutex guard;
                if(Mutex.TryOpenExisting(Monitor,out guard)){guard.Dispose();return;}
                using(var watcher=Process.Start(new ProcessStartInfo(Shortcuts.Host(),"--watch-start"){
                    UseShellExecute=false,CreateNoWindow=true
                })) {}
            } catch(Exception ex) { Runtime.Log("Наблюдение за установками • "+ex.Message); }
        }
        internal static int Initialize() {
            try {
                var device=new Engine();
                if(!device.Ready())return Shortcuts.SyncStart(Engine.Cached(),false)==0?0:1;
                device.Library();
                EnsureWatching();
                return device.MenuErrors==0?0:1;
            } catch(Exception ex) {Runtime.Log("Синхронизация меню «Пуск» • "+ex.Message);return 1;}
        }
        internal static void Watch() {
            bool created;
            using(var guard=new Mutex(true,Monitor,out created)) {
                if(!created)return;
                try {
                    var device=new Engine();
                    string last=null;
                    int failures=0;
                    while(Engine.PortOpen()) {
                        Thread.Sleep(8000);
                        if(!Engine.PortOpen())return;
                        try {
                            var state=device.MenuSnapshot();
                            if(state==null) {if(++failures>=12)return;continue;}
                            if(state!=last) {
                                device.Library();
                                if(device.MenuErrors==0) last=state;
                            }
                            failures=0;
                        } catch(Exception ex) {
                            if(++failures==1)Runtime.Log("Монитор меню «Пуск» • "+ex.Message);
                            if(failures>=12)return;
                        }
                    }
                } finally {guard.ReleaseMutex();}
            }
        }
    }
}
