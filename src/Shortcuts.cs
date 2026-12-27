using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OrbitDroid {
    public static partial class Shortcuts {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink {}
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ILink {
            void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder value,int length,IntPtr findData,int flags);
            void GetIDList(out IntPtr ptr);
            void SetIDList(IntPtr ptr);
            void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder value,int length);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string value);
            void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder value,int length);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string value);
            void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder value,int length);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string value);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int command);
            void SetShowCmd(int command);
            void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder value,int length,out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path,int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path,int reserved);
            void Resolve(IntPtr parent,int flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string value);
        }

        static readonly string Disabled=Path.Combine(Runtime.Root,"no-auto-shortcuts");
        public static bool Auto {
            get {return !File.Exists(Disabled);}
            set {
                Directory.CreateDirectory(Runtime.Root);
                if(!value) File.WriteAllText(Disabled,"off",Runtime.Utf);
                else if(File.Exists(Disabled)) File.Delete(Disabled);
            }
        }
        internal static string Hash(byte[] bytes) {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
        }
        // Keep links working if the portable EXE is moved or removed.
        internal static string Host() {
            string source=typeof(Shortcuts).Assembly.Location;
            string hash=Hash(File.ReadAllBytes(source));
            string dir=Path.Combine(Runtime.Root,"bin",hash.Substring(0,16));
            string exe=Path.Combine(dir,"OrbitDroid.exe");
            Directory.CreateDirectory(dir);
            if(!File.Exists(exe)) File.Copy(source,exe,false);
            if(!String.Equals(source,exe,StringComparison.OrdinalIgnoreCase) && Hash(File.ReadAllBytes(exe))!=hash)
                throw new IOException("Изменена локальная копия OrbitDroid. Создать ярлык не удалось.");
            return exe;
        }
        internal static string Clean(string name) {
            var bad=Path.GetInvalidFileNameChars();
            var value=new string((name??"").Where(c=>!bad.Contains(c)).ToArray());
            value=Regex.Replace(value,@"[\p{C}\s]+"," ").Trim(' ','.');
            if(value.Length>80)value=value.Substring(0,80).TrimEnd(' ','.');
            if(value.Length==0) value="Android";
            if(Regex.IsMatch(value,@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³])(\s*\.|$)",RegexOptions.IgnoreCase))
                value="Android "+value;
            return value;
        }
        static byte[] Frame(BitmapSource image,int size) {
            var visual=new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
            using(var dc=visual.RenderOpen()) dc.DrawImage(image,new Rect(0,0,size,size));
            var bmp=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);
            bmp.Render(visual);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
            using(var output=new MemoryStream()) {png.Save(output);return output.ToArray();}
        }
        internal static string Icon(Entry app,string fallback) {
            if(app==null || String.IsNullOrEmpty(app.Icon)) return fallback;
            try {
                byte[] raw=Convert.FromBase64String(app.Icon);
                string dir=Path.Combine(Runtime.Root,"icons");
                Directory.CreateDirectory(dir);
                string path=Path.Combine(dir,Hash(raw).Substring(0,24)+".ico");
                if(File.Exists(path))return path;
                var source=new BitmapImage();
                using(var data=new MemoryStream(raw)) {
                    source.BeginInit();source.StreamSource=data;source.DecodePixelWidth=112;
                    source.CacheOption=BitmapCacheOption.OnLoad;source.EndInit();source.Freeze();
                }
                int[] sizes={16,24,32,48,64,96,128,256};
                var images=sizes.Select(n=>Frame(source,n)).ToArray();
                var temp=path+"."+Guid.NewGuid().ToString("N");
                try {
                    using(var output=new BinaryWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write))) {
                        output.Write(new byte[]{0,0,1,0}); output.Write((ushort)sizes.Length);
                        int offset=6+sizes.Length*16;
                        for(int i=0;i<sizes.Length;i++) {
                            byte side=(byte)(sizes[i]%256);
                            output.Write(new byte[]{side,side,0,0,1,0,32,0});
                            output.Write(images[i].Length);output.Write(offset);offset+=images[i].Length;
                        }
                        foreach(var png in images)output.Write(png);
                    }
                    File.Move(temp,path);
                } finally {if(File.Exists(temp))File.Delete(temp);}
                return path;
            } catch(Exception ex) { Runtime.Log("Значок ярлыка: "+ex.Message);return fallback; }
        }
        static bool Matches(string path,string host,string args,string icon,bool start,out bool upgrade) {
            upgrade=false;
            if(start) {
                var existing=ReadManaged(path);
                if(existing==null || args!="--launch "+existing.Package)return false;
                upgrade=!SamePath(existing.Target,host) || !SamePath(existing.Icon,icon);
                return true;
            }
            var link=(ILink)new ShellLink();
            try {
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return false;
                ((IPersistFile)link).Load(path,0);
                var target=new StringBuilder(1024);
                var options=new StringBuilder(1024);
                link.GetPath(target,target.Capacity,IntPtr.Zero,4);
                link.GetArguments(options,options.Capacity);
                if(options.ToString()!=args)return false;
                if(String.Equals(target.ToString(),host,StringComparison.OrdinalIgnoreCase))return true;
                if(Deployment.KnownHost(target.ToString()) && Taskbar.ReadLink(link)==Taskbar.Id(args.Length==0?null:args.Substring(9))) {
                    upgrade=true;
                    return true;
                }
                const string v13="1D0A1D8E29DC86FCDB505948F91BC6305D5639FF7326A82FC1A170DB104ABE7A";
                string launcher=args.Length==0?"OrbitDroid":Taskbar.Id(args.Substring("--launch ".Length));
                string previous=Path.Combine(Runtime.Root,"bin",v13.Substring(0,16),launcher+".exe");
                if(SamePath(target.ToString(),previous) && File.Exists(previous) && Hash(File.ReadAllBytes(previous))==v13) {
                    upgrade=true;
                    return true;
                }
                foreach(string oldHash in new[]{"02BBE97B68F7A3F230AB91CAC183C639531CE5B91A469D22CD72750961A058EB",
                    "0E3E292EA61F54DFE4E02B1D2EA7CF6FD1554B7F3BE67560A0B15746B8CB3E67"}) {
                    string old=Path.Combine(Runtime.Root,"bin",oldHash.Substring(0,16),"OrbitDroid.exe");
                    if(String.Equals(target.ToString(),old,StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(old) && Hash(File.ReadAllBytes(old))==oldHash) {
                        upgrade=true;
                        return true;
                    }
                }
                return false;
            } catch(Exception){return false;}
            finally {Marshal.FinalReleaseComObject(link);}
        }
        public static string Create(Entry app) {
            return CreateAt(app,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
        }
        internal static string AddNewDesktopEntries(System.Collections.Generic.List<Entry> added) {
            if(added.Count==0 || !Auto)return null;
            int failed=0;
            var worker=new System.Threading.Thread(()=>{
                foreach(var item in added) {
                    try {Create(item);}
                    catch(Exception ex){failed++;Runtime.Log("Ярлык: "+ex.Message);}
                }
            });
            worker.SetApartmentState(System.Threading.ApartmentState.STA);
            worker.Start();worker.Join();
            if(failed>0)return "Не удалось добавить ярлык на рабочий стол. Повторите через меню приложения.";
            return added.Count==1?"Ярлык добавлен на рабочий стол.":"Ярлыки добавлены на рабочий стол.";
        }
        internal static string CreateAt(Entry app,string desktop,string common) {
            return WriteLink(app,desktop,common,false);
        }
        public static string Register(Entry app) {
            if(app==null || !Engine.IsPackage(app.Package))throw new ArgumentException("Нет приложения для регистрации.");
            return LockedMenu(()=>WriteLink(app,ProgramsFolder(),null,true));
        }
        static string WriteLink(Entry app,string desktop,string common,bool start) {
            if(app!=null && !Engine.IsPackage(app.Package)) throw new ArgumentException("Неверное имя пакета Android.");
            if(!Directory.Exists(desktop)) throw new DirectoryNotFoundException("Папка рабочего стола недоступна.");
            string host=app==null?Deployment.MainTarget():AppTarget.Ensure(app.Package), icon=Icon(app,host);
            string args=app==null?"":"--launch "+app.Package;
            string name=app==null?"OrbitDroid":Clean(app.Name)+(start?" (Android)":"");
            for(int i=0;i<100;i++) {
                string baseName=name+(i==0?"":start?" ("+(i+1)+")":i==1?" (Android)":" (Android "+i+")");
                string path=Path.Combine(desktop,baseName+".lnk");
                bool upgrade=false;
                if(File.Exists(path)) {
                    if(!Matches(path,host,args,icon,start,out upgrade))continue;
                    if(!upgrade)return path;
                }
                if(Directory.Exists(path) || File.Exists(Path.Combine(desktop,baseName+".url")) ||
                    (!String.IsNullOrEmpty(common) && (File.Exists(Path.Combine(common,baseName+".lnk")) ||
                    File.Exists(Path.Combine(common,baseName+".url")))))continue;
                string tmp=Path.Combine(desktop,".orbit-"+Guid.NewGuid().ToString("N")+".lnk");
                var link=(ILink)new ShellLink();
                try {
                    link.SetPath(host);
                    link.SetArguments(args);
                    link.SetWorkingDirectory(Path.GetDirectoryName(host));
                    link.SetDescription(app==null?"Библиотека приложений Android":name+" • Android 15 (OrbitDroid)");
                    link.SetIconLocation(icon,0);
                    link.SetShowCmd(1);
                    Taskbar.SetLink(link,app==null?null:app.Package);
                    ((IPersistFile)link).Save(tmp,true);
                    if(upgrade) {
                        bool same;
                        if(!Matches(path,host,args,icon,start,out same)||!same) throw new IOException("Ярлык изменён. Повторите операцию.");
                        File.Replace(tmp,path,null);
                    } else File.Move(tmp,path);
                    if(start || app==null)AppTarget.Notify(path,upgrade);
                    return path;
                } finally {
                    Marshal.FinalReleaseComObject(link);
                    if(File.Exists(tmp))File.Delete(tmp);
                }
            }
            throw new IOException("Не найдено свободное имя для ярлыка «"+name+"».");
        }
    }
}
