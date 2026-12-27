using System;
using System.IO;
using System.Text;
using System.Threading;
using OrbitDroid;

// Build with src/build.ps1 -Harness. Never starts an installer or an Android device.
class Harness {
    static int checks;
    static void Check(bool ok,string name) {
        if(!ok)throw new Exception(name);
        Console.WriteLine("OK "+name);checks++;
    }
    static void Reject(Action act,string name) {
        try {act();} catch(InvalidDataException){Check(true,name);return;}
        throw new Exception("Unexpectedly accepted "+name);
    }
    static string Json(string tag) {
        return "{\"tag_name\":\""+tag+"\",\"draft\":false,\"prerelease\":false,\"assets\":[{"+
            "\"id\":7777777777,\"name\":\"OrbitDroid-Setup.exe\",\"state\":\"uploaded\",\"size\":2445555,"+
            "\"digest\":\"sha256:"+new string('a',64)+"\"}]}";
    }
    static GitHubUpdates.Update Read(string json) {
        using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(json)))
            return GitHubUpdates.Parse(stream,new Version(1,7,0,0));
    }
    static void Offline() {
        var application=new System.Windows.Application();
        try {
            var main=(System.Windows.Window)System.Windows.Application.LoadComponent(new Uri("Main.xaml",UriKind.Relative));
            var pin=(System.Windows.Window)System.Windows.Application.LoadComponent(new Uri("Pin.xaml",UriKind.Relative));
            Check(main.FindName("Updates")!=null && pin.FindName("Label")!=null,"compiled WPF windows");
            Check(!Array.Exists(typeof(App).Assembly.GetManifestResourceNames(),
                x=>x.EndsWith(".xaml",StringComparison.OrdinalIgnoreCase)),"no XAML source resources");
        } finally {application.Shutdown();}
        Check(GitHubUpdates.Page=="https://github.com/SolovyanovDV/OrbitDroid/releases/","unified public channel");
        Check(GitHubUpdates.AssetRedirect(new Uri("https://release-assets.githubusercontent.com/file?signature=123")),"GitHub asset host");
        foreach(string url in new[]{"http://release-assets.githubusercontent.com/file",
            "https://objects.githubusercontent.com.evil.example/file","https://objects.githubusercontent.com:8888/file",
            "https://example.org@objects.githubusercontent.com/file","https://example.org/","/file"}) {
            Check(!GitHubUpdates.AssetRedirect(new Uri(url,UriKind.RelativeOrAbsolute)),"reject redirect "+url);
        }
        string valid=Json("v1.10");
        var r=Read(valid);
        Check(r.Version==new Version(1,10,0,0) && r.Id==7777777777L,"numeric version and asset ID");
        Check(Read(Json("v1.7"))==null && Read(Json("1.7.0"))==null && Read(Json("1.7.0.0"))==null,"same release");
        Check(Read(Json("v1.6.99"))==null,"no downgrade");
        Check(Read(Json("1.7.1"))!=null && Read(Json("v2.0"))!=null,"patch and major update");
        var transition=Read(Json("v1.7.1"));
        Check(transition.Version==new Version(1,7,1,0) && GitHubUpdates.Display(transition.Version)=="1.7.1",
            "1.7 recognizes the transition release");
        using(var json=new MemoryStream(Encoding.UTF8.GetBytes(Json("v1.7.1"))))
            Check(GitHubUpdates.Parse(json,transition.Version)==null,"no repeated offer across repositories");
        Check(Read(valid.Replace("draft\":false","draft\":true"))==null,"draft");
        Check(Read(valid.Replace("prerelease\":false","prerelease\":true"))==null,"preview");
        Reject(()=>Read(Json("v1.7-alpha")),"invalid stable version");
        Reject(()=>Read(Json("v1.7/other")),"untrusted tag");
        Reject(()=>Read(valid.Replace("OrbitDroid-Setup.exe","unexpected.exe")),"wrong asset");
        Reject(()=>Read(valid.Replace("uploaded","open")),"incomplete release");
        Reject(()=>Read(valid.Replace("sha256:","md5:")),"invalid digest");
        Reject(()=>Read(valid.Replace("2445555","134217728")),"oversized installer");
        Reject(()=>Read(valid.Replace("7777777777","0")),"missing ID");
        var duplicate=valid.Replace("]}",","+valid.Substring(valid.IndexOf("[")+1));
        Reject(()=>Read(duplicate),"duplicate installer");
        string self=typeof(Harness).Assembly.Location;
        using(var input=File.OpenRead(self)) {
            r.Size=input.Length;
            Reject(()=>GitHubUpdates.Verify(r,self,input),"digest mismatch");
            r.Hash=Shortcuts.Hash(File.ReadAllBytes(self));
            Reject(()=>GitHubUpdates.Verify(r,self,input),"version mismatch");
            r.Size+=1;
            Reject(()=>GitHubUpdates.Verify(r,self,input),"length mismatch");
        }
        bool cancelled=false;
        try {GitHubUpdates.Latest(new Version(1,0,0,0),new CancellationToken(true));}
        catch(OperationCanceledException){cancelled=true;}
        Check(cancelled,"cancel before network access");
    }
    static void Online() {
        var release=GitHubUpdates.Latest(new Version(0,0,0,0),CancellationToken.None);
        Check(release!=null,"public GitHub release "+(release==null?"":release.Tag));
        string path=null;
        try {
            double progress=0;
            path=GitHubUpdates.Download(release,CancellationToken.None,x=>progress=x);
            Check(progress==1 && File.Exists(path),"asset downloaded and verified");
            Console.WriteLine(release.Size+" bytes / SHA-256 "+release.Hash);
            var installed=GitHubUpdates.Latest(GitHubUpdates.Current,CancellationToken.None);
            Check((installed!=null)==(release.Version>GitHubUpdates.Current),"current build matches expected result");
            if(release.Version<=GitHubUpdates.Current) {
                bool refused=false;
                try {GitHubUpdates.StartSetup(release,Path.Combine(Path.GetDirectoryName(path),"missing.exe"));}
                catch(InvalidOperationException){refused=true;}
                Check(refused,"equal or older installer blocked before launch");
            }
        } finally {GitHubUpdates.Discard(path);}
        Check(!File.Exists(path),"temporary installer removed");
        using(var stop=new CancellationTokenSource()) {
            bool cancelled=false;
            try {path=GitHubUpdates.Download(release,stop.Token,x=>stop.Cancel());}
            catch(OperationCanceledException){cancelled=true;}
            finally {GitHubUpdates.Discard(path);}
            Check(cancelled,"cancel during anonymous download");
        }
    }
    [STAThread] static int Main(string[] args) {
        try {
            Offline();
            if(args.Length==1 && args[0]=="--online")Online();
            Console.WriteLine("PASS "+checks);return 0;
        } catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
