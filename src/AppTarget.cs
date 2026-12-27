using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace OrbitDroid {
    // Separate shell targets are useful even when Windows starts a pinned executable
    // without the original arguments. The filename carries only the application's ID.
    public static class AppTarget {
        const string Prefix="OrbitDroid.Android.P";
        static string PathFor(string package) {
            if(!Engine.IsPackage(package))throw new ArgumentException("Неверное имя пакета.");
            var folder=Path.GetDirectoryName(Shortcuts.Host());
            return Path.Combine(folder,Taskbar.Id(package)+".exe");
        }
        public static string Ensure(string package) {
            var target=PathFor(package);
            var source=typeof(AppTarget).Assembly.Location;
            if(String.Equals(source,target,StringComparison.OrdinalIgnoreCase))return target;
            if(!File.Exists(target)) {
                var stage=target+"."+Guid.NewGuid().ToString("N")+".tmp";
                try {
                    File.Copy(source,stage,false);
                    try {File.Move(stage,target);}
                    catch(IOException){if(!File.Exists(target))throw;}
                } finally {if(File.Exists(stage))File.Delete(stage);}
            }
            if(Shortcuts.Hash(File.ReadAllBytes(target))!=Shortcuts.Hash(File.ReadAllBytes(source)))
                throw new IOException("Запускаемый файл приложения изменился. Проверьте копию OrbitDroid.");
            return target;
        }
        public static string ImplicitPackage() {
            string source=typeof(AppTarget).Assembly.Location;
            string id=Path.GetFileNameWithoutExtension(source);
            if(!id.StartsWith(Prefix,StringComparison.OrdinalIgnoreCase))return null;
            var app=Engine.Cached().FirstOrDefault(e=>String.Equals(Taskbar.Id(e.Package),id,StringComparison.OrdinalIgnoreCase));
            if(app==null)throw new InvalidOperationException("В библиотеке больше нет этого приложения. Откройте OrbitDroid и нажмите F5.");
            return app.Package;
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern void SHChangeNotify(int change,uint flags,[MarshalAs(UnmanagedType.LPWStr)]string item,IntPtr other);
        public static void Notify(string shortcut,bool updated) {
            SHChangeNotify(updated?0x2000:2,0x1005,shortcut,IntPtr.Zero);
        }
        internal static void Removed(string shortcut) {
            SHChangeNotify(4,0x1005,shortcut,IntPtr.Zero);
        }
    }
}
