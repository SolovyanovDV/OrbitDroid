using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

namespace OrbitDroid {
    // Both endpoints are fixed. Only a numeric asset id from the release is used.
    internal static class GitHubUpdates {
        internal const string Repo="SolovyanovDV/OrbitDroid-Releases";
        const string Endpoint="https://api.github.com/repos/"+Repo+"/releases/";
        internal const string Page="https://github.com/"+Repo+"/releases/";
        internal const string FileName="OrbitDroid-Setup.exe";
        const int MaxInstaller=100*1024*1024;
        internal static readonly Version Current=typeof(App).Assembly.GetName().Version;
        static readonly string Disabled=Path.Combine(Runtime.Root,"no-update-checks");
        internal static bool Automatic {
            get {return !File.Exists(Disabled);}
            set {
                if(value) {if(File.Exists(Disabled))File.Delete(Disabled);}
                else {Directory.CreateDirectory(Runtime.Root);File.WriteAllText(Disabled,"off",Runtime.Utf);}
            }
        }
        internal static string Display(Version v) {return v.ToString(v.Revision>0?4:v.Build>0?3:2);}
        [DataContract] sealed class Release {
            [DataMember(IsRequired=true)] public string tag_name {get;set;}
            [DataMember(IsRequired=true)] public bool draft {get;set;}
            [DataMember(IsRequired=true)] public bool prerelease {get;set;}
            [DataMember] public Asset[] assets {get;set;}
        }
        [DataContract] sealed class Asset {
            [DataMember] public long id {get;set;}
            [DataMember] public string name {get;set;}
            [DataMember] public string state {get;set;}
            [DataMember] public long size {get;set;}
            [DataMember] public string digest {get;set;}
        }
        internal sealed class Update {
            internal string Tag,Hash;
            internal Version Version;
            internal long Id,Size;
        }
        internal static Update Parse(Stream json,Version installed) {
            var serializer=new DataContractJsonSerializer(typeof(Release),
                new DataContractJsonSerializerSettings {MaxItemsInObjectGraph=4096,IgnoreExtensionDataObject=true});
            var r=(Release)serializer.ReadObject(json);
            if(r==null || String.IsNullOrEmpty(r.tag_name))throw new InvalidDataException("Нет версии релиза.");
            if(r.draft || r.prerelease)return null;
            var match=Regex.Match(r.tag_name,@"\A[vV]?([0-9]{1,5}(?:\.[0-9]{1,5}){1,3})\z");
            Version v;
            if(!match.Success || !Version.TryParse(match.Groups[1].Value,out v) ||
                new[]{v.Major,v.Minor,v.Build,v.Revision}.Any(n=>n>65535))
                throw new InvalidDataException("Не удалось определить версию релиза на GitHub.");
            v=new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision));
            if(v<=installed)return null;
            var choices=(r.assets??new Asset[0]).Where(a=>a!=null && a.name==FileName).ToArray();
            if(choices.Length!=1 || choices[0].state!="uploaded" || choices[0].id<=0 ||
               choices[0].size<1 || choices[0].size>MaxInstaller)
                throw new InvalidDataException("Для нового релиза пока нет подходящего установщика.");
            var file=choices[0];
            if(!Regex.IsMatch(file.digest??"", @"\Asha256:[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("GitHub не указал SHA-256 установщика. Загрузка остановлена.");
            return new Update{Tag=r.tag_name,Version=v,Hash=file.digest.Substring(7),Id=file.id,Size=file.size};
        }
        internal static bool AssetRedirect(Uri uri) {
            if(uri==null || !uri.IsAbsoluteUri || uri.Scheme!=Uri.UriSchemeHttps ||
               !uri.IsDefaultPort || uri.UserInfo.Length!=0 || uri.Fragment.Length!=0)return false;
            return uri.Host=="release-assets.githubusercontent.com" || uri.Host=="objects.githubusercontent.com" ||
                   uri.Host=="github-releases.githubusercontent.com";
        }
        // Public HTTPS requests only. No shell, browser cookies, GitHub credentials or CLI.
        static void Fetch(long asset,Stream dest,long limit,CancellationToken cancel,Action<double> progress) {
            bool metadata=asset==0;
            Uri url=new Uri(Endpoint+(metadata?"latest":"assets/"+asset.ToString(CultureInfo.InvariantCulture)));
            for(int hop=0;hop<=3;hop++) {
                cancel.ThrowIfCancellationRequested();
                var request=(HttpWebRequest)WebRequest.Create(url);
                request.UserAgent="OrbitDroid/"+Display(Current);
                request.Accept=metadata?"application/vnd.github+json":"application/octet-stream";
                request.AllowAutoRedirect=false;
                request.UseDefaultCredentials=false;
                request.Credentials=null;
                request.Timeout=request.ReadWriteTimeout=metadata?25000:45000;
                request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                using(cancel.Register(request.Abort))
                using(var response=(HttpWebResponse)request.GetResponse()) {
                    int status=(int)response.StatusCode;
                    if(!metadata && (status==301 || status==302 || status==303 || status==307 || status==308)) {
                        Uri next;
                        if(!Uri.TryCreate(response.Headers["Location"],UriKind.Absolute,out next) || !AssetRedirect(next))
                            throw new InvalidDataException("GitHub вернул неожиданный адрес загрузки. Установка отменена.");
                        url=next;
                        continue;
                    }
                    if(response.StatusCode!=HttpStatusCode.OK)
                        throw new IOException("GitHub вернул неожиданный ответ. Повторите проверку позже.");
                    if(response.ContentLength>limit ||
                       (!metadata && response.ContentLength>=0 && response.ContentLength!=limit))
                        throw new InvalidDataException("Размер ответа GitHub не совпадает с ожидаемым.");
                    using(var input=response.GetResponseStream()) {
                        byte[] block=new byte[65536];
                        long total=0;int n;
                        while((n=input.Read(block,0,block.Length))>0) {
                            cancel.ThrowIfCancellationRequested();
                            total+=n;
                            if(total>limit)throw new InvalidDataException("Размер ответа GitHub превысил ожидаемый.");
                            dest.Write(block,0,n);
                            if(progress!=null)progress((double)total/limit);
                        }
                        if(!metadata && total!=limit)throw new InvalidDataException("Установщик загружен не полностью.");
                    }
                    return;
                }
            }
            throw new IOException("Слишком много перенаправлений при загрузке с GitHub.");
        }
        static void Read(long asset,Stream dest,long limit,CancellationToken cancel,Action<double> progress) {
            cancel.ThrowIfCancellationRequested();
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(asset==0?25:180)))
            using(var stop=CancellationTokenSource.CreateLinkedTokenSource(timeout.Token,cancel)) {
                try {
                    Fetch(asset,dest,limit,stop.Token,progress);
                } catch(WebException ex) {
                    using(var response=ex.Response as HttpWebResponse) {
                        if(ex.Status==WebExceptionStatus.Timeout)
                            throw new TimeoutException("GitHub не ответил вовремя. Повторите проверку позже.");
                        if(response!=null) {
                            int code=(int)response.StatusCode;
                            if(code==429 || (code==403 && response.Headers["X-RateLimit-Remaining"]=="0"))
                                throw new IOException("Достигнут лимит запросов GitHub. Повторите позже или откройте релизы в браузере.");
                            if(code==404)throw new IOException("Релиз или установщик недоступен. Повторите проверку позже.");
                        }
                        throw new IOException("Не удалось связаться с GitHub. Проверьте подключение к интернету или откройте релизы в браузере.");
                    }
                } finally {
                    cancel.ThrowIfCancellationRequested();
                    if(timeout.IsCancellationRequested)throw new TimeoutException("GitHub не ответил вовремя. Повторите проверку позже.");
                }
            }
        }
        internal static Update Latest(Version installed,CancellationToken cancel) {
            using(var json=new MemoryStream()) {
                Read(0,json,2*1024*1024,cancel,null);
                json.Position=0;
                return Parse(json,installed);
            }
        }
        internal static void Verify(Update update,string path,Stream input) {
            if(input.Length!=update.Size)throw new InvalidDataException("Размер установщика не совпадает.");
            input.Position=0;
            using(var sha=SHA256.Create()) {
                string digest=BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");
                if(!String.Equals(update.Hash,digest,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Контрольная сумма SHA-256 не совпадает. Запуск отменён.");
            }
            var v=FileVersionInfo.GetVersionInfo(path);
            if((v.ProductName??"").Trim()!="OrbitDroid" || (v.FileDescription??"").Trim()!="Установка OrbitDroid" ||
               new Version(v.FileMajorPart,v.FileMinorPart,v.FileBuildPart,v.FilePrivatePart)!=update.Version)
                throw new InvalidDataException("Установщик не соответствует версии OrbitDroid на GitHub.");
        }
        internal static string Download(Update update,CancellationToken token,Action<double> progress) {
            string dir=Path.Combine(Path.GetTempPath(),"OrbitDroid-"+Guid.NewGuid().ToString("N"));
            string path=Path.Combine(dir,FileName);
            Directory.CreateDirectory(dir);
            try {
                using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    Read(update.Id,output,update.Size,token,progress);
                using(var input=File.OpenRead(path))Verify(update,path,input);
                token.ThrowIfCancellationRequested();
                return path;
            } catch {Discard(path);throw;}
        }
        internal static void Discard(string path) {
            if(path==null)return;
            try {
                var dir=Directory.GetParent(path);
                if(dir==null || dir.Parent==null || !Regex.IsMatch(dir.Name,@"\AOrbitDroid-[a-f0-9]{32}\z") ||
                   !Deployment.Equal(dir.Parent.FullName.TrimEnd('\\'),Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\')) ||
                   Path.GetFileName(path)!=FileName || (dir.Attributes&FileAttributes.ReparsePoint)!=0)return;
                File.Delete(path);Directory.Delete(dir.FullName,false);
            } catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal static void StartSetup(Update update,string path) {
            if(update.Version<=Current)throw new InvalidOperationException("Уже установлена эта или более новая версия.");
            using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                Verify(update,path,input);
                using(var setup=Process.Start(new ProcessStartInfo(path){
                    UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(path)
                })) {
                    if(setup==null)throw new IOException("Не удалось открыть мастер установки.");
                }
            }
        }
    }
}
