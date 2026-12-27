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
            return GitHubUpdates.Parse(stream,new Version(1,6,0,0));
    }
    static void Offline() {
        string valid=Json("v1.10");
        var r=Read(valid);
        Check(r.Version==new Version(1,10,0,0) && r.Id==7777777777L,"numeric version and asset ID");
        Check(Read(Json("v1.6"))==null && Read(Json("1.6.0"))==null && Read(Json("1.6.0.0"))==null,"same release");
        Check(Read(Json("v1.5.99"))==null,"no downgrade");
        Check(Read(Json("1.6.1"))!=null && Read(Json("v2.0"))!=null,"patch and major update");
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
        Check(release!=null,"private GitHub release "+(release==null?"":release.Tag));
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
    }
    [STAThread] static int Main(string[] args) {
        try {
            Offline();
            if(args.Length==1 && args[0]=="--online")Online();
            Console.WriteLine("PASS "+checks);return 0;
        } catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
