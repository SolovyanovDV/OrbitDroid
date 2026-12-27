using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

namespace OrbitDroid {
    internal static class Deployment {
        internal static readonly string Exe=typeof(Deployment).Assembly.Location;
        static readonly string Here=Path.GetDirectoryName(Exe);
        const string Local="OrbitDroid.AndroidData.v1", Shared="OrbitDroid.Existing.v1";
        const string Mark="OrbitDroid.install";
        const string ProfileMark=".orbitdroid-profile";
        const string OldLocation=".orbitdroid-1.5-location";
        const string Previous="F37A8A5BEA4E20920E1C9620AB4359E38E5CE49979D8AA5C27B09B21827E1CD0";
        const string Release15="EB348E5EF9FF5547291649EFCA502D0BAC95A2614096AF4B8003BF1856AA6B67";
        const string BuildMark=".orbitdroid-build";
        static string previousBuild;
        internal static readonly string Legacy=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OrbitDroid");
        static readonly Lazy<string> Digest=new Lazy<string>(()=>Shortcuts.Hash(File.ReadAllBytes(Exe)));
        internal static string CurrentHash {get{return Digest.Value;}}
        internal static bool Equal(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        static string Mode(string dir) {
            string path=Path.Combine(dir,Mark);
            return File.Exists(path)?File.ReadAllText(path).Trim():"";
        }
        static bool InstalledHere {
            get {return Equal(Path.GetFileName(Exe),"OrbitDroid.exe") && (Mode(Here)==Local || Mode(Here)==Shared);}
        }
        internal static string DataRoot() {
            if(Mode(Here)==Local)return Path.Combine(Here,"AndroidData");
            // Copies launched from a Windows shortcut live in AndroidData\bin\<build>.
            var parent=Directory.GetParent(Here);
            if(parent!=null && Equal(parent.Name,"bin") && parent.Parent!=null &&
                Equal(parent.Parent.Name,"AndroidData") && parent.Parent.Parent!=null &&
                Mode(parent.Parent.Parent.FullName)==Local)return parent.Parent.FullName;
            // A taskbar pin may still name a 1.4 launcher. Follow a migration only
            // when the destination is a local installation of this same binary.
            if(parent!=null && Equal(parent.FullName,Path.Combine(Legacy,"bin")) &&
               Regex.IsMatch(Path.GetFileName(Here),@"\A[0-9A-F]{16}\z")) {
                string path=Path.Combine(Here,OldLocation);
                if(File.Exists(path)) {
                    string folder=File.ReadAllText(path,Encoding.UTF8);
                    if(Regex.IsMatch(folder,@"\A[A-Za-z]:\\") && Mode(folder)==Local) {
                        string main=Path.Combine(folder,"OrbitDroid.exe");
                        if(File.Exists(main) && new FileInfo(main).Length==new FileInfo(Exe).Length &&
                           Shortcuts.Hash(File.ReadAllBytes(main))==CurrentHash)return Path.Combine(folder,"AndroidData");
                    }
                }
            }
            return Legacy;
        }
        internal static string MainTarget() {return InstalledHere?Exe:Shortcuts.Host();}
        internal static bool IsBin(string folder) {
            return Equal(folder,Path.Combine(Runtime.Root,"bin")) ||
                (!Equal(Runtime.Root,Legacy) && Equal(folder,Path.Combine(Legacy,"bin")));
        }
        internal static bool KnownHost(string file) {
            if(!File.Exists(file) || (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return false;
            string dir=Path.GetDirectoryName(file);
            if(!IsBin(Path.GetDirectoryName(dir)) ||
                !Regex.IsMatch(Path.GetFileName(dir),@"\A[0-9A-F]{16}\z") ||
                !Regex.IsMatch(Path.GetFileName(file),@"\AOrbitDroid(\.Android\.P[0-9A-F]{28})?\.exe\z") ||
                new FileInfo(file).Length>2097152)return false;
            string hash=Shortcuts.Hash(File.ReadAllBytes(file));
            return hash==CurrentHash || hash==Previous || hash==Release15 || hash==previousBuild ||
                hash=="1D0A1D8E29DC86FCDB505948F91BC6305D5639FF7326A82FC1A170DB104ABE7A" ||
                hash=="0E3E292EA61F54DFE4E02B1D2EA7CF6FD1554B7F3BE67560A0B15746B8CB3E67" ||
                hash=="02BBE97B68F7A3F230AB91CAC183C639531CE5B91A469D22CD72750961A058EB";
        }
        internal static bool IsMaintenance(string arg) {
            return arg=="--od-install" || arg=="--od-desktop" || arg=="--od-remove" || arg=="--od-keep";
        }
        static void CheckFolder(string dir) {
            if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Обнаружена перенаправленная папка. Файлы сохранены.\n"+dir);
        }
        static void EmptyFolder(string dir) {
            if(Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir);
        }
        static void ManageHosts(string root,bool remove) {
            string bin=Path.Combine(root,"bin");
            if(!Directory.Exists(bin))return;
            CheckFolder(root);
            CheckFolder(bin);
            bool redirect=!Equal(Runtime.Root,root);
            foreach(var dir in Directory.GetDirectories(bin)) {
                if(!Regex.IsMatch(Path.GetFileName(dir),@"\A[0-9A-F]{16}\z"))continue;
                CheckFolder(dir);
                string link=Path.Combine(dir,OldLocation);
                bool ours=File.Exists(link) && (File.GetAttributes(link)&FileAttributes.ReparsePoint)==0 &&
                    Equal(File.ReadAllText(link,Runtime.Utf),Here);
                if(redirect && remove && !ours)continue;
                foreach(string host in Directory.GetFiles(dir,"OrbitDroid*.exe")) {
                    if(!KnownHost(host))continue;
                    if(remove){
                        if(!redirect || Shortcuts.Hash(File.ReadAllBytes(host))==CurrentHash)File.Delete(host);
                        continue;
                    }
                    // Refresh existing pins in place, including the 1.4 and 1.5 bootstrap releases.
                    string oldHash=Shortcuts.Hash(File.ReadAllBytes(host));
                    if(oldHash==CurrentHash || (oldHash!=Previous && oldHash!=Release15 && oldHash!=previousBuild))continue;
                    if(redirect && !ours) {
                        if(File.Exists(link))continue;
                        using(var output=new StreamWriter(new FileStream(link,FileMode.CreateNew),Runtime.Utf))output.Write(Here);
                        ours=true;
                    }
                    string stage=host+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try {
                        File.Copy(Exe,stage);
                        if(KnownHost(host))File.Replace(stage,host,null);
                    } finally {if(File.Exists(stage))File.Delete(stage);}
                }
                if(remove && ours)File.Delete(link);
                if(remove)EmptyFolder(dir);
            }
            if(remove)EmptyFolder(bin);
        }
        static void CheckTree(string dir) {
            CheckFolder(dir);
            foreach(var item in Directory.EnumerateFileSystemEntries(dir)) {
                var attr=File.GetAttributes(item);
                if((attr&FileAttributes.ReparsePoint)!=0)throw new IOException("Данные содержат ссылку. Папка сохранена.\n"+item);
                if((attr&FileAttributes.Directory)!=0)CheckTree(item);
            }
        }
        static void RemoveData() {
            string dir=Runtime.Root;
            string mark=Path.Combine(dir,ProfileMark);
            if(!(Equal(dir,Legacy)||Equal(dir,Path.Combine(Here,"AndroidData"))) ||
                !File.Exists(mark) || File.ReadAllText(mark)!=Runtime.Id || Engine.PortOpen())return;
            if(MessageBox.Show("Также удалить среду Android, установленные в ней приложения, аккаунты и настройки с этого компьютера?\n\n"+
                dir+"\n\nЭто действие нельзя отменить. Выберите «Нет», чтобы сохранить данные для переустановки.",
                "Данные OrbitDroid",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            CheckFolder(dir);
            var folders=new[]{"sdk","home","downloads","scrcpy-win64-v5.2","icons"}.Select(n=>Path.Combine(dir,n)).Where(Directory.Exists).ToList();
            foreach(var folder in folders)CheckTree(folder);
            if(Engine.PortOpen())throw new IOException("Сначала выключите Android.");
            if(File.Exists(Runtime.Adb)) {
                bool ownServer=Process.GetProcessesByName("adb").Any(p=>{
                    using(p) {try{return Equal(p.MainModule.FileName,Runtime.Adb);}catch(Exception){return false;}}
                });
                if(ownServer)using(var p=Process.Start(Engine.Info(Runtime.Adb,"-P 5049 kill-server")))p.WaitForExit(5000);
            }
            foreach(var folder in folders)Directory.Delete(folder,true);
            foreach(var name in new[]{"library.tsv","index.jar","favorites.txt","orbit.log","orbit.log.prev",
                "software-graphics","no-auto-shortcuts","no-update-checks",BuildMark,ProfileMark})File.Delete(Path.Combine(dir,name));
            EmptyFolder(dir);
        }
        internal static int Maintain(string arg) {
            if(!InstalledHere || !IsMaintenance(arg))return 2;
            try {
                bool remove=arg=="--od-remove" || arg=="--od-keep";
                if(remove) {
                    Shortcuts.Integrate(true,false);
                    if(Directory.Exists(Runtime.Root)) {
                        CheckFolder(Runtime.Root);
                        ManageHosts(Runtime.Root,true);
                        if(!Equal(Runtime.Root,Legacy))ManageHosts(Legacy,true);
                        if(arg=="--od-remove")RemoveData();
                    }
                } else {
                    Directory.CreateDirectory(Runtime.Root);
                    CheckFolder(Runtime.Root);
                    var build=Path.Combine(Runtime.Root,BuildMark);
                    if(File.Exists(build)) {
                        CheckFolder(build);
                        var hash=File.ReadAllText(build,Runtime.Utf).Trim();
                        if(Regex.IsMatch(hash,@"\A[0-9A-F]{64}\z"))previousBuild=hash;
                    }
                    var mark=Path.Combine(Runtime.Root,ProfileMark);
                    if(!File.Exists(mark))using(var stream=new StreamWriter(new FileStream(mark,FileMode.CreateNew),Runtime.Utf))stream.Write(Runtime.Id);
                    ManageHosts(Runtime.Root,false);
                    if(!Equal(Runtime.Root,Legacy))ManageHosts(Legacy,false);
                    Shortcuts.Integrate(false,arg=="--od-desktop");
                    string temp=build+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try {
                        File.WriteAllText(temp,CurrentHash,Runtime.Utf);
                        if(File.Exists(build))File.Replace(temp,build,null);else File.Move(temp,build);
                    } finally {if(File.Exists(temp))File.Delete(temp);}
                }
                return 0;
            } catch(Exception ex) {
                Runtime.Log("Установка OrbitDroid • "+ex);
                return 1;
            }
        }
    }

    public static partial class Shortcuts {
        static string OwnedShortcut(string path) {
            var link=(ILink)new ShellLink();
            try {
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return null;
                ((IPersistFile)link).Load(path,0);
                var b=new StringBuilder(1024);
                link.GetPath(b,b.Capacity,IntPtr.Zero,4);
                var target=b.ToString();
                if(!SamePath(target,Deployment.Exe) && !Deployment.KnownHost(target))return null;
                b.Clear();link.GetArguments(b,b.Capacity);
                string args=b.ToString();
                string pkg=args.StartsWith("--launch ",StringComparison.Ordinal)?args.Substring(9):null;
                if((args.Length>0 && !Engine.IsPackage(pkg)) || Taskbar.ReadLink(link)!=Taskbar.Id(pkg))return null;
                b.Clear();link.GetDescription(b,b.Capacity);
                if(pkg==null)return b.ToString()=="Библиотека приложений Android"?"":null;
                return b.ToString().EndsWith(" • Android 15 (OrbitDroid)",StringComparison.Ordinal)?pkg:null;
            } catch(Exception){return null;}
            finally {Marshal.FinalReleaseComObject(link);}
        }
        internal static void Integrate(bool remove,bool desktop) {
            LockedMenu(()=>{
                string programs=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"OrbitDroid");
                string desk=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if(!remove) {
                    programs=ProgramsFolder();
                    WriteLink(null,programs,null,false);
                    var apps=Engine.Cached();
                    if(Reconcile(programs,apps,false)!=0)throw new IOException("Не удалось обновить все ярлыки меню «Пуск».");
                    if(desktop || (File.Exists(Path.Combine(desk,"OrbitDroid.lnk")) &&
                         OwnedShortcut(Path.Combine(desk,"OrbitDroid.lnk"))==""))Create(null);
                    foreach(var app in apps) {
                        string file=Path.Combine(desk,Clean(app.Name)+".lnk");
                        if(File.Exists(file) && OwnedShortcut(file)==app.Package)Create(app);
                    }
                } else {
                    foreach(var folder in new[]{programs,desk}) {
                        if(!Directory.Exists(folder))continue;
                        CheckMenu(folder);
                        foreach(var file in Directory.GetFiles(folder,"*.lnk")) {
                            if(OwnedShortcut(file)==null)continue;
                            File.Delete(file);AppTarget.Removed(file);
                        }
                    }
                    if(Directory.Exists(programs) && !Directory.EnumerateFileSystemEntries(programs).Any())Directory.Delete(programs);
                }
                return true;
            });
        }
    }
}
