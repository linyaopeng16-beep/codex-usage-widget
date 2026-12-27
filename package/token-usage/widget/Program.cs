using System;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.ComponentModel;
using System.Drawing;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed class Reader<T> : IDisposable where T : class, new() {
    private readonly string script;
    readonly int timeout;
    public Reader(string name,int timeoutMs=90000){script=name;timeout=timeoutMs;}
    public bool Busy {get{return Volatile.Read(ref busy)!=0;}}
    private Process child;
    private string previous;
    private volatile T last;
    private int busy;
    private volatile bool stopping;
    private readonly object gate = new object();
    internal T Current { get { return last; } }
    internal Process Start() {
        var dir=AppDomain.CurrentDomain.BaseDirectory;
        string python=Path.GetFullPath(Path.Combine(dir,"..","runtime","python.exe"));
        if(!File.Exists(python))throw new FileNotFoundException("Embedded Python");
        var psi=new ProcessStartInfo(python,"-I -B -u -X utf8 "+script);
        psi.WorkingDirectory=dir;
        psi.CreateNoWindow=true; psi.UseShellExecute=false;
        psi.WindowStyle=ProcessWindowStyle.Hidden;
        psi.RedirectStandardInput=psi.RedirectStandardOutput=psi.RedirectStandardError=true;
        var p=Process.Start(psi);
        p.ErrorDataReceived+=delegate { }; p.BeginErrorReadLine();
        return p;
    }
    public void Request(string query,Func<T,bool> more=null) {
        if(stopping || Interlocked.CompareExchange(ref busy,1,0)!=0)return;
        // A progressive request must never expose an earlier account's result.
        if(more!=null){last=null;previous=null;}
        ThreadPool.QueueUserWorkItem(delegate {
            bool received=false;
            try {
                Process p;
                lock(gate) {
                    if(stopping)return;
                    if(child==null || child.HasExited) {
                        if(child!=null)child.Dispose();
                        child=Start();
                    }
                    p=child;
                }
                p.StandardInput.WriteLine(query);
                p.StandardInput.Flush();
                for(int part=0;part<2;part++){
                    var task=p.StandardOutput.ReadLineAsync();
                    if(!task.Wait(timeout))throw new TimeoutException();
                    string line=task.Result;
                    if(String.IsNullOrEmpty(line) || line.Length>2097152)throw new InvalidDataException();
                    if(line!=previous) {
                        last=new JavaScriptSerializer().Deserialize<T>(line)??new T();
                        previous=line;
                    }
                    if(more==null||!more(last))break;
                    if(part!=0)throw new InvalidDataException();
                    received=true;
                }
            } catch(Exception) {
                if(!received)last=new T();
                previous=null;CloseChild();
            } finally {Interlocked.Exchange(ref busy,0);}
        });
    }
    private void CloseChild(){
        lock(gate){
            if(child==null)return;
            try {child.StandardInput.Close();}catch(Exception){}
            child.Dispose();child=null;
        }
    }
    public void Dispose(){stopping=true;CloseChild();}
}

// Only anonymous aggregates may enter the on-disk cache. Session pages and
// titles stay in memory. Keep the last good view on error.
internal sealed class HistoryState {
    private readonly string path;
    private History observed;
    private readonly object gate=new object();
    private volatile History pending;
    internal History Current { get;private set; }
    internal bool Failed { get;private set; }
    internal bool Live { get {return observed!=null && !Failed;} }
    internal static string CacheFile {
        get {
            // Do not mix a custom CODEX_HOME with the default user's snapshots.
            if(!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("CODEX_HOME")))return null;
            string dir=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return String.IsNullOrEmpty(dir)?null:Path.Combine(dir,"CodexUsageWidget","history-v1.json");
        }
    }
    internal HistoryState(string file){
        path=file;
        if(path==null)return;
        try{
            var info=new FileInfo(path);
            if(!info.Exists||info.Length>262144)return;
            var h=new JavaScriptSerializer().Deserialize<History>(File.ReadAllText(path));
            if(Valid(h)&&h.errors==0)Current=h;
        }catch(Exception){ /* An unreadable cache must not prevent startup. */ }
    }
    static bool Valid(History h){
        DateTime dt;
        if(h==null||!h.ok||h.periods==null||h.daily==null||h.hours==null||
           !DateTime.TryParseExact(h.today+" "+h.stamp,"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out dt)||
           dt.Date>DateTime.Today||dt.Date<DateTime.Today.AddDays(-7))return false;
        if(h.daily.Count!=182||h.hours.Count!=30||h.hours.Values.Any(v=>v==null||v.Length!=24))return false;
        foreach(string key in new[]{"all","30","7"}){
            Summary p;
            if(!h.periods.TryGetValue(key,out p)||p==null||p.models==null||p.models.Any(m=>m==null))return false;
        }
        return true;
    }
    internal bool Accept(History h) {
        if(h==null||ReferenceEquals(h,observed))return false;
        observed=h;
        Failed=!Valid(h);
        if(Failed)return true;
        Current=h;
        if(path!=null && h.errors==0 && h.listing==null){
            pending=h;
            ThreadPool.QueueUserWorkItem(delegate{
                lock(gate){
                    if(ReferenceEquals(pending,h))Save(path,h);
                }
            });
        }
        return true;
    }
    internal static void Save(string file,History data){
        if(file==null||!Valid(data)||data.errors!=0)return;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string tmp=file+".new";
            var totals=new {data.ok,data.stamp,data.today,data.errors,data.periods,data.daily,data.hours};
            File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(totals));
            if(File.Exists(file))File.Replace(tmp,file,null);
            else File.Move(tmp,file);
        }catch(Exception){ /* Read-only profile or full disk: continue in memory. */ }
    }
}

internal sealed class MeterContext : ApplicationContext {
    private readonly Anchor anchor=new Anchor();
    private readonly Bubble bubble;
    private readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
    private readonly Stopwatch clock=Stopwatch.StartNew();
    private readonly Reader<Reading> reader=new Reader<Reading>("meter_server.py");
    private readonly Reader<History> history=new Reader<History>("history.py");
    // Keep account snapshots separate from local history, its disk cache and its refresh timer.
    private readonly Reader<AccountUsage> account=new Reader<AccountUsage>("account.py",18000);
    private readonly HistoryState stats=new HistoryState(HistoryState.CacheFile);
    private readonly Reading waiting=new Reading();
    private readonly EventWaitHandle visible=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\CodexUsageWidget.Visible");
    private readonly EventWaitHandle ready=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\CodexUsageWidget.Ready");
    private readonly EventWaitHandle loaded=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\CodexUsageWidget.History");
    private Reading rendered;
    private History renderedHistory;
    private AccountUsage renderedAccount;
    private IntPtr host;
    private bool shown, busy, details;
    readonly UpdateAgent updates=new UpdateAgent();
    private long next, nextRoute, lastScan=-60000;
    private int lastRevision;
    private string requestedList;
    public MeterContext(){
        anchor.OpenThread=delegate(string uri){
            if(host==IntPtr.Zero || Desktop.Foreground!=host || !Desktop.OpenThread(uri))return false;
            next=0;
            return true;
        };
        bubble=new Bubble(anchor);
        bubble.Quit=delegate {ExitThread();};
        bubble.Changed=delegate {Tick(null,EventArgs.Empty);};
        timer.Tick+=Tick;
        timer.Interval=100;
        timer.Start();
    }
    private void Conceal(){
        if(shown){
            Desktop.Hide(bubble.Handle);
            shown=details=false;visible.Reset();anchor.Reset();renderedAccount=null;
        }
        timer.Interval=380;
    }
    private void Tick(object sender,EventArgs args){
        try{
            var fg=Desktop.Foreground;
            int pid;Rectangle area;float scale;
            if(!Desktop.Host(fg,out pid,out area,out scale)){Conceal();return;}
            if(fg!=host){host=fg;anchor.Reset();next=0;}
            long now=clock.ElapsedMilliseconds;
            updates.Poll(now,anchor.WantsUpdate,anchor.InstallRequested);
            anchor.WantsUpdate=anchor.InstallRequested=false;
            var status=updates.Current;
            if(anchor.UpdateStatus!=status){
                anchor.Cancel();anchor.UpdateStatus=status;anchor.Revision++;
            }
            var prior=anchor.Location;
            var data=reader.Current??waiting;
            anchor.ObserveCompactions(data);
            anchor.Update(area,scale,Desktop.Mouse,now,anchor.Pinned && Bubble.ButtonDown);
            if(!anchor.IsAccount)renderedAccount=null;
            bool opening=anchor.SessionVisible&&!details;
            details=anchor.SessionVisible;
            if(!shown||opening)next=0;
            // Check navigation between usage reads without repeatedly scanning the database.
            bool refresh=now>=next||data.state=="switching";
            if(!reader.Busy&&(refresh||now>=nextRoute)){
                reader.Request((refresh?"":"?")+pid.ToString());
                nextRoute=now+250;
                if(refresh)next=now+(details||!data.ok?500:1500);
            }
            // Give the local route check one frame before showing old data.
            if(opening&&reader.Busy){timer.Interval=16;return;}
            bool open=anchor.Mode==View.History&&!anchor.IsAccount;
            bool remote=anchor.Mode==View.History&&anchor.IsAccount;
            if(anchor.BeginAccount(now,account.Busy,account.Current))
                account.Request("stream",result=>result.partial);
            // Page requests reuse the same worker's in-memory deduplicated history.
            // During a scan, let the UI change tabs freely and send the newest key once idle.
            string desired=open&&anchor.ListTab?anchor.ListKey:null;
            if(!history.Busy){
                bool scan=lastScan<0 || (remote&&now-lastScan>=30000) || (open && (now-lastScan>=30000 || anchor.WantsRefresh ||
                    (stats.Current==null && now-lastScan>8000)));
                if(scan || (desired!=null&&requestedList!=desired)){
                    if(scan)lastScan=now;
                    requestedList=desired;
                    history.Request(desired==null?"refresh":(scan?"refresh ":"list ")+desired);
                    anchor.WantsRefresh=false;
                }
            }
            bool changed=stats.Accept(history.Current);
            if(stats.Live&&!wasLoaded){loaded.Set();wasLoaded=true;}
            // Only a live, error-free local total may be used for the same-day comparison.
            var snapshot=open||(remote&&stats.Live&&stats.Current.errors==0)?stats.Current:null;
            bool updating=remote?(anchor.WantsAccount||account.Busy):(open&&history.Busy);
            anchor.AccountBusy=remote&&updating;
            // Show the first Token report immediately. On a manual refresh keep
            // the complete panel stable until the new quota fields are ready.
            var usage=remote&&!anchor.WantsAccount?account.Current:null;
            if(remote&&updating&&!anchor.WantsAccount&&renderedAccount!=null&&renderedAccount.ok&&
               (usage==null||(usage.partial&&!renderedAccount.partial)))usage=renderedAccount;
            bool repaint=!shown||lastRevision!=anchor.Revision||data!=rendered||
                         renderedHistory!=snapshot||renderedAccount!=usage||busy!=updating||(open&&changed);
            if(repaint){
                using(var art=Design.Render(anchor,data,snapshot,updating,stats.Failed,usage))
                    Desktop.Paint(bubble.Handle,art,anchor.Location);
                renderedAccount=usage;
                lastRevision=anchor.Revision;rendered=data;renderedHistory=snapshot;busy=updating;
                if(data.ok)ready.Set();else ready.Reset();
            }
            if(!shown||prior!=anchor.Location||repaint){
                if(Desktop.Foreground!=fg){Conceal();return;}
                Desktop.Position(bubble.Handle,anchor.Location);
                if(!shown){shown=true;visible.Set();}
            }
            timer.Interval=anchor.Pinned?23:anchor.Mode==View.Peek?45:65;
        }catch(Win32Exception){Conceal();}catch(ArgumentException){Conceal();}
    }
    private bool wasLoaded;
    protected override void Dispose(bool disposing) {
        if(disposing){
            updates.Stop();timer.Stop();timer.Dispose();bubble.Dispose();reader.Dispose();history.Dispose();account.Dispose();
            visible.Dispose();ready.Dispose();loaded.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal static class Program {
    [STAThread]
    static int Main(string[] args) {
        if(args.Length!=0){
            if(args.Length!=1||args[0]!="--self-test")return 3;
            try{
                if(UpdateAgent.Local==null)return 4;
                var dir=AppDomain.CurrentDomain.BaseDirectory;
                var python=Path.GetFullPath(Path.Combine(dir,"..","runtime","python.exe"));
                var psi=new ProcessStartInfo(python,"-I -B -X utf8 -c \"import sys,sqlite3,compression.zstd;sys.path.insert(0,'.');import meter_server,history,account;assert history.dash.tu.load_pricing_catalog(env={})\"");
                psi.UseShellExecute=false;psi.WorkingDirectory=dir;psi.CreateNoWindow=true;
                using(var worker=Process.Start(psi)){
                    if(!worker.WaitForExit(10000)||worker.ExitCode!=0)return 4;
                }
                return 0;
            }catch(Exception){return 4;}
        }
        bool created;
        using(var singleton=new Mutex(true,@"Local\CodexUsageWidget.Mutex",out created)) {
            if(!created)return 0;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var context=new MeterContext())Application.Run(context);
            singleton.ReleaseMutex();
            return 0;
        }
    }
}
