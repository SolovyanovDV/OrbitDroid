using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace OrbitDroid {
    public static class Taskbar {
        [StructLayout(LayoutKind.Sequential, Pack=4)] struct Key {
            public Guid format; public uint id;
            public Key(uint id) { format=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"); this.id=id; }
        }
        [StructLayout(LayoutKind.Explicit, Size=24)] struct Value {
            [FieldOffset(0)] public ushort type;
            [FieldOffset(8)] public IntPtr ptr;
        }
        [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IStore {
            void GetCount(out uint count);
            void GetAt(uint n,out Key key);
            void GetValue(ref Key key,out Value value);
            void SetValue(ref Key key,ref Value value);
            void Commit();
        }
        [DllImport("shell32.dll",PreserveSig=false)] static extern void SHGetPropertyStoreForWindow(IntPtr hwnd,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out IStore store);
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref Value value);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] public static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
        public static string Id(string package) {
            if(package==null)return "OrbitDroid.Library";
            using(var sha=SHA256.Create()) return "OrbitDroid.Android.P"+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(package)),0,14).Replace("-","");
        }
        static void Set(IStore store,uint id,string text) {
            var key=new Key(id);
            var v=new Value {type=31,ptr=Marshal.StringToCoTaskMemUni(text)};
            try {store.SetValue(ref key,ref v);}
            finally {PropVariantClear(ref v);}
        }
        public static void SetLink(object link,string package) {
            var store=(IStore)link;
            Set(store,5,Id(package));
            store.Commit();
        }
        static IStore Properties(IntPtr hwnd) {
            var iid=typeof(IStore).GUID;
            IStore store;
            SHGetPropertyStoreForWindow(hwnd,ref iid,out store);
            return store;
        }
        internal static string ReadLink(object link) {
            var k=new Key(5);Value v;((IStore)link).GetValue(ref k,out v);
            try {return v.type==31 ? Marshal.PtrToStringUni(v.ptr):"";}
            finally {PropVariantClear(ref v);}
        }
        public static string Read(IntPtr hwnd) {
            var s=Properties(hwnd);
            try {return ReadLink(s);}
            finally {Marshal.ReleaseComObject(s);}
        }
        public static void Stamp(IntPtr hwnd,string package,string title,string host,string icon) {
            var store=Properties(hwnd);
            try {
                Set(store,2,"\""+host+"\" --launch "+package);
                Set(store,3,icon+",0");
                Set(store,4,title);
                Set(store,5,Id(package));
            } finally {Marshal.ReleaseComObject(store);}
        }
    }
}
