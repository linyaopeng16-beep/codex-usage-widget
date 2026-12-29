using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal sealed class UpdateInfo {
    public string version {get;set;}
    public string sha256 {get;set;}
    public int bytes {get;set;}
    internal bool FromMirror; // Set locally, never taken from the manifest.
    internal bool Confirmed; // Both existing feeds described the exact same package.
    internal string FileName {get{return "Codex-Meter-v"+version+"-win-x64.exe";}}
    internal static Version ParseVersion(string s) {
        if(s==null||!Regex.IsMatch(s,@"\A(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\z"))
            throw new InvalidDataException("version");
        return new Version(s);
    }
    internal static UpdateInfo Parse(string json) {
        if(String.IsNullOrWhiteSpace(json)||json.Length>4096)throw new InvalidDataException();
        var info=new JavaScriptSerializer{MaxJsonLength=4096,RecursionLimit=4}.Deserialize<UpdateInfo>(json);
        if(info==null||info.bytes<1024||info.bytes>64*1024*1024||
           !Regex.IsMatch(info.sha256??"", @"\A[a-f0-9]{64}\z"))throw new InvalidDataException();
        ParseVersion(info.version);
        return info;
    }
    internal bool NewerThan(string local){return ParseVersion(version)>ParseVersion(local);}
    internal bool Matches(Stream s){
        if(s.Length!=bytes)return false;
        s.Position=0;
        using(var h=SHA256.Create())
            return BitConverter.ToString(h.ComputeHash(s)).Replace("-","").ToLowerInvariant()==sha256;
    }
}

// The feed supplies version, length and digest only. Both paths and filenames
// are fixed by this client. Never execute an address or a command from JSON.
internal sealed class UpdateAgent {
    internal const string Primary="https://linyaopeng16-beep.github.io/codex-usage-widget/";
    internal const string Mirror="https://raw.githubusercontent.com/linyaopeng16-beep/codex-usage-widget/main/docs/";
    internal const string Contents="https://api.github.com/repos/linyaopeng16-beep/codex-usage-widget/contents/docs/";
    const int CheckTimeoutMs=6500;
    internal static readonly string Local=ReadVersion();
    internal static string ReadVersion(){
        string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","VERSION");
        try{
            string s=File.ReadAllText(path).Trim();
            UpdateInfo.ParseVersion(s);
            return s;
        }catch(Exception){return null;}
    }

    internal sealed class State {
        internal readonly string Label, Version;
        internal readonly bool Busy;
        internal State(string label,string version=null,bool busy=false){Label=label;Version=version;Busy=busy;}
    }
    static readonly State Idle=new State("检查更新");
    volatile State state=Idle;
    volatile bool disposed;
    int running;
    long next=10000,clearAfter;
    UpdateInfo offer;
    internal State Current {get{return state;}}
    internal void Stop(){disposed=true;}

    static void Fetch(string uri,Stream output,int cap,bool installer,Action<int> progress) {
        if((ServicePointManager.SecurityProtocol & SecurityProtocolType.Tls12)==0 &&
           (int)ServicePointManager.SecurityProtocol!=0)ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var req=(HttpWebRequest)WebRequest.Create(uri);
        req.Method="GET";
        req.UserAgent="CodexMeter-Windows";
        if(uri.StartsWith(Contents,StringComparison.Ordinal))req.Accept="application/vnd.github.raw+json";
        req.AllowAutoRedirect=false;
        req.UseDefaultCredentials=false;
        req.Timeout=installer?20000:CheckTimeoutMs;
        req.ReadWriteTimeout=installer?15000:CheckTimeoutMs;
        req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        using(var response=(HttpWebResponse)req.GetResponse()) {
            if(response.StatusCode!=HttpStatusCode.OK || response.ContentLength>cap ||
               (installer&&response.ContentLength>=0&&response.ContentLength!=cap))throw new InvalidDataException();
            using(var input=response.GetResponseStream()) {
                byte[] buf=new byte[installer?65536:4096];
                int n,total=0,last=-1;
                var clock=Stopwatch.StartNew();
                while((n=input.Read(buf,0,buf.Length))>0){
                    total+=n;
                    if(total>cap||clock.ElapsedMilliseconds>(installer?120000:12000))throw new InvalidDataException();
                    output.Write(buf,0,n);
                    int percent=(int)(total*100L/cap);
                    if(progress!=null&&last!=percent){progress(percent);last=percent;}
                }
            }
        }
    }
    static string ReadManifest(string host){
        using(var s=new MemoryStream()){
            Fetch(host+"latest.json",s,4096,false,null);
            return Encoding.UTF8.GetString(s.ToArray());
        }
    }
    static UpdateInfo TryRead(string host,Func<string,string> read){
        try{
            var info=UpdateInfo.Parse(read(host));
            info.FromMirror=host==Mirror;
            return info;
        }catch(Exception){return null;} // A failed request or invalid JSON only excludes this host.
    }
    internal static UpdateInfo Check(){return Check(ReadManifest,CheckTimeoutMs);}
    internal static UpdateInfo Check(Func<string,string> read,int timeoutMs){
        // A valid response may be stale. Give both hosts the same time budget.
        var pagesTask=Task.Factory.StartNew(()=>TryRead(Primary,read));
        var rawTask=Task.Factory.StartNew(()=>TryRead(Mirror,read));
        Task.WaitAll(new Task[]{pagesTask,rawTask},timeoutMs);
        var pages=pagesTask.IsCompleted?pagesTask.Result:null;
        var raw=rawTask.IsCompleted?rawTask.Result:null;
        if(pages!=null && raw!=null)
            pages.Confirmed=pages.version==raw.version && pages.bytes==raw.bytes && pages.sha256==raw.sha256;
        if(raw!=null&&(pages==null||raw.NewerThan(pages.version)))return raw;
        if(pages!=null)return pages;
        throw new IOException("Update service unavailable");
    }
    internal static void Download(UpdateInfo info,Action<string> fetch){
        var hosts=info.FromMirror?new[]{Mirror,Primary}:new[]{Primary,Mirror};
        foreach(string host in hosts){
            try{fetch(host+info.FileName);return;}
            catch(WebException ex){if(ex.Response!=null)ex.Response.Close();}
        }
        // A valid Raw manifest does not guarantee that its larger EXE is available.
        // Use the API only for transport failures and keep the original manifest's digest.
        fetch(Contents+info.FileName+"?ref=main");
    }

    // Explicit checks offer a button. Only a scheduled check can install unattended.
    internal void ApplyCheck(UpdateInfo feed,string local,string folder,bool manual,Action<UpdateInfo,bool> install) {
        offer=feed.NewerThan(local)?feed:null;
        if(offer==null){
            state=manual?new State("已是最新"):Idle;
            return;
        }
        state=new State("一键升级",offer.version);
        if(manual || !feed.Confirmed || disposed)return;
        try{
            if(!AutoUpdateSettings.CanAttempt(folder,feed.version))return;
            state=new State("下载中 0%",feed.version,true);
            install(feed,true);
        }catch(Exception){
            // Keep the offer for a manual retry, including on first-check download failures.
            state=new State("升级失败 · 重试",feed.version);
        }
    }

    // Called from the existing window timer only. Network and disk work never run on that thread.
    internal void Poll(long now,bool manual,bool install) {
        if(disposed||Volatile.Read(ref running)!=0||Local==null)return;
        if(!manual&&!install){
            if(clearAfter==0 && state!=Idle && !state.Busy && state.Version==null)clearAfter=now+5000;
            if(clearAfter>0&&now>=clearAfter){state=Idle;clearAfter=0;}
            if(now<next)return;
        }
        if(install && offer==null)return;
        if(Interlocked.CompareExchange(ref running,1,0)!=0)return;
        clearAfter=0;
        next=now+6*60*60*1000;
        var prior=offer;
        if(install)state=new State("下载中 0%",prior.version,true);
        else if(manual)state=new State("检查中…",null,true);
        ThreadPool.QueueUserWorkItem(delegate {
            try{
                if(install){
                    Install(prior,false);
                }else{
                    ApplyCheck(Check(),Local,Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..")),manual,Install);
                }
            }catch(Exception){
                state=prior!=null?new State(install?"升级失败 · 重试":"一键升级",prior.version)
                        :manual?new State("检查失败"):Idle;
            }finally{Interlocked.Exchange(ref running,0);}
        });
    }

    void Install(UpdateInfo info,bool automatic) {
        if(!info.NewerThan(Local))throw new InvalidDataException();
        string dir=Path.Combine(Path.GetTempPath(),"CodexMeter-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,info.FileName);
        var target=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory).Parent;
        if(target==null||target.Parent==null||target.Parent.Parent==null||
           !String.Equals(target.Name,"token-usage",StringComparison.OrdinalIgnoreCase)||
           !String.Equals(target.Parent.Name,"skills",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
        Process child=null;
        try{
            using(var s=new FileStream(file,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
                Download(info,delegate(string url){
                    s.SetLength(0);s.Position=0;
                    Fetch(url,s,info.bytes,true,delegate(int n){
                        if(disposed)throw new OperationCanceledException();
                        state=new State("下载中 "+n+"%",info.version,true);
                    });
                });
                s.Flush();
            }
            state=new State("正在校验",info.version,true);
            using(var s=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(!info.Matches(s)||disposed)throw new InvalidDataException();
                if(automatic && (!info.Confirmed || !AutoUpdateSettings.MarkAttempt(target.FullName,info.version)))
                    throw new OperationCanceledException();
                if(disposed)throw new OperationCanceledException();
                var start=new ProcessStartInfo(file,(automatic?"--auto-update ":"--update ")+Process.GetCurrentProcess().Id);
                start.WorkingDirectory=dir;
                start.UseShellExecute=false;
                start.EnvironmentVariables["CODEX_HOME"]=target.Parent.Parent.FullName;
                state=new State("升级中…",info.version,true);
                child=Process.Start(start);
            }
            // The installer asks this window to close only after offline preflight.
            // If we are still here when it finishes, keep the old widget working.
            if(child==null)throw new IOException();
            child.WaitForExit();
            if(!disposed)throw new IOException();
        }finally{
            if(child!=null)child.Dispose();
            try{File.Delete(file);Directory.Delete(dir,false);}catch(Exception){}
        }
    }
}
