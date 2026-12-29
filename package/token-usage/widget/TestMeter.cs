using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

internal static class TestMeter {
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Box r);
    [StructLayout(LayoutKind.Sequential)]struct Box { public int l,t,r,b; }
    static void Check(bool b,string msg){if(!b)throw new Exception(msg);}
    static Point Center(Rectangle r){return new Point(r.Left+r.Width/2,r.Top+r.Height/2);}
    static Point Hit(Anchor a,int id){
        if(id==Anchor.BadgeId)return Center(a.Badge);
        Point p=Center(id>=Anchor.Cell?a.Tile(id-Anchor.Cell):Anchor.Button(id));
        if(a.Mode==View.History&&id!=Anchor.Back&&id!=Anchor.Local&&id!=Anchor.Account&&id!=Anchor.Close&&id!=Anchor.Refresh)
            p.Y+=Anchor.Bar;
        if(id==Anchor.UpdateId)p=Center(a.UpdateButton);
        if(id==Anchor.Link||id==Anchor.Quit)p.Y+=a.CompactionHeight+(a.HasOffer?36:0);
        return new Point(a.Panel.Left+(int)(p.X*a.Scale),a.Panel.Top+(int)(p.Y*a.Scale));
    }
    static void Click(Anchor a,int id){
        var pt=Hit(a,id);
        Check(a.Hit(pt)==id,"missed control "+id);
        a.Press(pt);a.Release(pt);
    }
    static void Layout(Rectangle r,float s){
        CheckCompactions(r,s);
        var a=new Anchor();Point away=new Point(r.Left-50,r.Top-50);
        a.Update(r,s,away,0,false);
        var start=a.Badge;var pt=Center(start);
        Check(r.Contains(start)&&a.Mode==View.Closed,"initial");
        a.Update(r,s,pt,1,false);a.Update(r,s,pt,150,false);
        Check(a.Mode==View.Closed,"early hover");
        a.Update(r,s,pt,200,false);
        Check(a.Mode==View.Peek&&a.Badge==start&&r.Contains(a.Panel),"peek");
        var bridge=new Point(pt.X,a.Panel.Bottom+1);
        a.Update(r,s,bridge,260,false);a.Update(r,s,bridge,520,false);
        Check(a.Mode==View.Peek,"bridge");
        a.Update(r,s,away,530,false);a.Update(r,s,away,810,false);
        Check(a.Mode==View.Closed,"leave");
        Click(a,Anchor.BadgeId);a.Update(r,s,pt,850,false);a.Update(r,s,away,1900,false);
        Check(a.Mode==View.Session&&a.Pinned&&a.SessionVisible&&r.Contains(a.Panel)&&a.Badge==start,"direct click pins session");
        Check(a.Hit(Center(a.Panel))==0,"session body is not a history control");
        a.Update(r,s,away,1910,true);
        Check(a.Mode==View.Closed&&!a.Pinned,"outside click closes session");
        a.Update(r,s,pt,1920,false);a.Press(pt);
        a.Update(r,s,pt,2110,false);Check(a.Mode==View.Peek&&!a.Pinned,"hold across hover");
        var preview=a.Panel;
        a.Release(pt);a.Update(r,s,pt,2120,false);a.Update(r,s,away,2150,false);a.Update(r,s,away,2500,false);
        Check(a.Mode==View.Session&&a.Panel==preview&&a.Pinned,"same session stays pinned after hover");
        a.Update(r,s,Center(a.Panel),2510,true);a.Update(r,s,Center(a.Panel),2520,false);
        Check(a.Mode==View.Session,"press in panel stays open");
        Click(a,Anchor.Link);a.Update(r,s,away,2540,false);
        Check(a.Mode==View.History&&a.Pinned&&!a.SessionVisible&&r.Contains(a.Panel)&&a.Badge==start,"history via link");
        Click(a,Anchor.Sessions);
        Check(a.ListTab&&a.ListKey=="all recent user 0","default conversation list");
        CheckAccount(a);
        a.SessionCount=13;a.SessionRows=6;
        CheckConversationClick(r,s);
        Click(a,Anchor.Next);
        Check(a.Page==1&&a.ListKey=="all recent user 1","list next");
        Check(a.Wheel(Center(a.Panel),-120)&&a.Page==2,"list wheel");
        a.Wheel(Center(a.Panel),-120);Check(a.Page==2,"last page");
        Click(a,Anchor.Prev);Click(a,Anchor.ByToken);
        Check(a.ListKey=="all tokens user 0","sort and reset");
        Click(a,Anchor.ByCost);Click(a,Anchor.Month);Click(a,Anchor.Scope);
        Check(a.ListKey=="30 cost all 0","scope and cost");
        Click(a,Anchor.Recent);Click(a,Anchor.Scope);Click(a,Anchor.All);
        Check(a.ListKey=="all recent user 0","recent and user");
        Check(a.Hit(Center(a.Panel))>=Anchor.Row,"rows never hit the heatmap");
        Click(a,Anchor.Back);a.Update(r,s,away,2550,false);
        Check(a.Mode==View.Session&&a.Pinned&&a.Panel==preview,"back from list");
        Click(a,Anchor.Link);a.Update(r,s,away,2560,false);
        Check(a.Tab==Anchor.Overview,"back to overview");
        a.ModelCount=11;
        Click(a,Anchor.Week);
        foreach(bool models in new[]{false,true}){
            if(models){Click(a,Anchor.Models);Click(a,Anchor.Next);}
            var back=Hit(a,Anchor.Back);
            Click(a,Anchor.Back);a.Update(r,s,back,2570,false);a.Update(r,s,away,2840,false);
            Check(a.Mode==View.Session&&a.Pinned&&a.Panel==preview&&a.Badge==start,"back pins session");
            Click(a,Anchor.Link);a.Update(r,s,away,2850,false);
            Check(a.Mode==View.History&&!a.ModelTab&&a.Page==0&&a.Period=="7","reopen heatmap after back");
        }
        Click(a,Anchor.Models);Click(a,Anchor.Next);Check(a.Page==1,"next");Click(a,Anchor.Prev);
        Click(a,Anchor.Overview);
        Check(!a.ModelTab&&a.Page==0,"overview");
        foreach(int filter in new int[]{Anchor.Week,Anchor.Month,Anchor.All}) {
            Click(a,filter);
            for(int i=0;i<a.Rows*a.Columns;i++)Check(a.Hit(Hit(a,i+Anchor.Cell))==Anchor.Cell+i,"tile");
        }
        Click(a,Anchor.Refresh);Check(a.WantsRefresh,"refresh");
        a.Press(Hit(a,Anchor.Close));a.Release(Hit(a,Anchor.Month));
        Check(a.Mode==View.History,"cancel click");
        Click(a,Anchor.Close);a.Update(r,s,away,3050,false);
        a.Update(r,s,pt,3100,false);a.Update(r,s,pt,3450,false);
        Click(a,Anchor.Link);a.Update(r,s,away,3510,false);
        Check(a.Mode==View.History,"peek link");
        a.Update(r,s,away,3550,true);Check(a.Mode==View.Closed,"outside dismiss");
        a.Update(r,s,away,3570,false);
        Click(a,Anchor.BadgeId);a.Update(r,s,pt,3680,false);Click(a,Anchor.BadgeId);
        a.Update(r,s,pt,4000,false);a.Update(r,s,pt,4400,false);
        Check(a.Mode==View.Closed,"badge close stays closed");
        r.Offset(230,-65);r.Width+=100;a.Update(r,s,away,4500,false);
        Check(a.Badge.Right==start.Right+330&&a.Badge.Bottom==start.Bottom-65,"position");
        a.Update(r,s,Center(a.Badge),4600,false);a.Update(r,s,Center(a.Badge),5080,false);
        Check(a.Mode==View.Peek&&!a.Pinned,"hover after unpin");
        Click(a,Anchor.BadgeId);a.Update(r,s,Center(a.Badge),5090,false);
        Click(a,Anchor.UpdateId);
        Check(a.WantsUpdate&&!a.InstallRequested&&a.Pinned,"manual check");
        a.WantsUpdate=false;
        a.UpdateStatus=new UpdateAgent.State("一键升级","1.3.0");
        a.Update(r,s,away,5110,false);
        Check(r.Contains(a.Panel),"update panel bounds");
        Click(a,Anchor.UpdateId);
        Check(a.WantsUpdate&&a.InstallRequested,"click to install");
        a.UpdateStatus=new UpdateAgent.State("正在校验","1.3.0",true);
        Check(a.Hit(Hit(a,Anchor.UpdateId))==0,"busy update disabled");
        Click(a,Anchor.Link);a.Update(r,s,away,5140,false);
        Click(a,Anchor.Back);a.Update(r,s,away,5170,false);
        Check(a.SessionVisible&&a.HasOffer,"updates survive history");
        Click(a,Anchor.Quit);Check(a.Quitting,"exit from pinned details");
    }
    static void CheckRemaining(){
        var d=new Reading{ok=true,capacity=200,used=65,tokens=20000};
        Check(d.Remaining==135&&Design.Percent(d.Fraction)=="33%"&&Design.Percent(d.Fraction,true)=="67%",
            "use latest context, not cumulative tokens, and round only once");
        d.used=199;
        Check(d.Remaining==1&&Design.Percent(d.Fraction,true)=="<1%"&&Design.Percent(d.Fraction)==">99%","almost full");
        d.used=0;
        Check(d.Remaining==200&&Design.Percent(d.Fraction,true)=="100%","empty context");
        d.used=201;
        Check(d.Remaining==0&&Design.Percent(d.Fraction,true)=="0%","never report negative space");
        foreach(double? value in new double?[]{null,-1,Double.NaN,Double.PositiveInfinity}){
            d.used=value;
            Check(!d.Remaining.HasValue,"ignore invalid context");
        }
        d.used=1;d.capacity=0;
        Check(!d.Remaining.HasValue,"unknown window");
        d.capacity=100;d.ok=false;
        Check(!d.Remaining.HasValue,"clear remaining space while switching conversations");
        var reset=new DateTimeOffset(new DateTime(2027,1,1,0,5,0,DateTimeKind.Local));
        var now=reset.AddMinutes(-10);
        Check(Design.ResetTime(reset.ToUnixTimeSeconds(),now)=="1/1 00:05","local reset across midnight");
        Check(Design.ResetTime(null,now)==null&&Design.ResetTime(reset.ToUnixTimeSeconds(),reset)==null&&
            Design.ResetTime(long.MaxValue,now)==null,"unknown, expired or invalid reset");
    }
    static void CheckCompactions(Rectangle area,float scale){
        var a=new Anchor{Mode=View.Session};
        var d=new Reading{ok=true,source="id"};
        a.ObserveCompactions(d);
        Check(a.DetailHeight==Anchor.PeekH,"legacy snapshot has unchanged layout");
        var first=new Compaction{at="2026-01-01 08:05:02",before=.81725,after=.1526};
        var pending=new Compaction{at="2026-01-02 03:04:05",before=.9};
        Check(Design.ContextChange(first)=="81.73% → 15.26%","precise compaction percentage");
        Check(Design.ContextChange(pending)=="90.00% → —","do not infer missing usage");
        Check(Design.ContextChange(new Compaction{after=0})=="— → 0.00%","zero differs from unknown");
        d.compactions=new[]{first};
        a.ObserveCompactions(d);a.Update(area,scale,Point.Empty,0,false);
        Check(a.CompactionCount==1&&a.CompactionIndex==0&&area.Contains(a.Panel),"single event fits");
        Check(a.Hit(Hit(a,Anchor.Older))==0&&a.Hit(Hit(a,Anchor.Newer))==0,"no navigation for one event");
        using(var pic=Design.Render(a,d,null,false))Check(pic.Height>=a.Panel.Height,"compaction panel");
        d.ok=true;d.used=187700;d.capacity=258400;d.ctxFresh=9600;d.ctxRead=177900;d.ctxOutput=200;
        d.compactions=new[]{first,pending};
        a.ObserveCompactions(d);a.Update(area,scale,Point.Empty,1,false);
        Check(a.CompactionIndex==1&&a.Hit(Hit(a,Anchor.Newer))==0,"newest first");
        Click(a,Anchor.Older);a.ObserveCompactions(d);
        Check(a.CompactionIndex==0&&a.Hit(Hit(a,Anchor.Older))==0,"stable previous record");
        Click(a,Anchor.Newer);
        Check(a.Wheel(Hit(a,Anchor.Older),120)&&a.CompactionIndex==0,"scroll older");
        Check(a.Wheel(Hit(a,Anchor.Newer),-120)&&a.CompactionIndex==1,"scroll newer");
        Check(!a.Wheel(Hit(a,Anchor.Quit),120),"no scroll on footer");
        foreach(bool offer in new[]{false,true}){
            if(offer)a.UpdateStatus=new UpdateAgent.State("一键升级","2.0.0");
            a.Update(area,scale,Point.Empty,2,false);
            Check(area.Contains(a.Panel),"expanded panel inside bounds");
            using(var pic=Design.Render(a,d,null,false)){}
            Check(a.Hit(Hit(a,Anchor.Quit))==Anchor.Quit,"quit still accessible");
            Click(a,Anchor.UpdateId);
            Check(a.WantsUpdate&&a.InstallRequested==offer,"update still accessible");
            a.WantsUpdate=a.InstallRequested=false;
            Click(a,Anchor.Link);a.Update(area,scale,Point.Empty,3,false);
            Check(a.Mode==View.History,"history link after compression");
            Click(a,Anchor.Back);a.Update(area,scale,Point.Empty,4,false);
        }
        a.Mode=View.Peek;Click(a,Anchor.Older);
        Check(a.CompactionIndex==0,"paging in hover preview");
        a.Reset();Check(a.CompactionIndex==1,"newest on reopen");
        d.source="recent";a.ObserveCompactions(d);
        Check(a.CompactionCount==0,"never show another thread's events on a fallback");
        d.source="id";a.ObserveCompactions(d);a.ObserveCompactions(new Reading{state="switching"});
        Check(a.CompactionCount==0&&a.CompactionHeight==0,"no cross-thread event leak");
    }
    static void CheckAccount(Anchor a){
        Check(!a.IsAccount&&!a.WantsAccount,"local by default");
        Click(a,Anchor.Account);
        Check(a.IsAccount&&a.WantsAccount&&!a.ListTab&&!a.ModelTab&&a.VisibleList==null,"account switch");
        a.WantsAccount=false;
        Check(a.Hit(Hit(a,Anchor.Sessions))==0&&a.Hit(Hit(a,Anchor.Models))==0,"hidden local tabs");
        Check(!a.Wheel(Center(a.Panel),-120)&&a.LinkAt(Anchor.Row)==null,"no account session controls");
        var today=new DateTime(2026,1,2);
        var data=new AccountUsage{ok=true,stamp="12:00",today="2026-01-02",lifetime=6000000000L,weeklyRemaining=0,
            daily=new System.Collections.Generic.Dictionary<string,long>{{"2026-01-02",0},{"2025-12-31",5000000000L}}};
        var local=new History{ok=true,today=data.today,daily=new System.Collections.Generic.Dictionary<string,long>{{data.today,400}}};
        local.periods=new System.Collections.Generic.Dictionary<string,Summary>{
            {"all",new Summary{tokens=4000000,pricedTokens=3000000,cost=3,unpriced=1}},
            {"30",new Summary{tokens=500000,cost=1}},
            {"7",new Summary{tokens=2000000,pricedTokens=0,unpriced=2}}
        };
        Check(Design.AccountMoney(1000000,Design.AccountRate(local,data.today,"all"))=="¥7","exclude unknown rates and round up");
        Check(Design.AccountMoney(1000000,Design.AccountRate(local,data.today,"30"))=="¥13","period price and round down");
        Check(Design.AccountMoney(1000000000,0.000001)=="¥6,700","whole yuan with grouping");
        Check(Design.AccountMoney(1250,1)=="¥8,376","round half yuan away from zero");
        Check(Design.AccountMoney(200,Design.AccountRate(local,data.today,"7"))=="未计价","no usable price");
        Check(Design.AccountMoney(0,null)=="¥0","reported zero is distinct from missing data");
        Check(Design.AccountRate(null,data.today,"all")==null,"never infer a rate from account totals");
        Check(Design.LocalComparison(local,data)==400&&data.daily[data.today]==0,"compare without padding account");
        local.today="2026-01-01";
        Check(Design.AccountRate(local,data.today,"all")==null,"skip stale samples");
        Check(Design.LocalComparison(local,data)==null,"never compare different dates");
        local.today=data.today;local.errors=1;
        Check(Design.AccountRate(local,data.today,"30")==null,"skip failed local reads");
        Check(Design.LocalComparison(local,data)==null,"skip incomplete local totals");
        local.errors=0;local.daily[data.today]=0;
        Check(Design.LocalComparison(local,data)==null,"no warning when aligned");
        local.daily[data.today]=400;
        a.AccountBusy=true;
        for(int i=0;i<7;i++)Click(a,Anchor.Refresh);
        Check(!a.WantsAccount&&!a.WantsRefresh,"in-flight refresh cannot queue another request");
        using(var current=Design.Render(a,new Reading(),local,true,false,data))
        using(var first=Design.Render(a,new Reading(),local,true,false,null)){
            int y=(int)((Anchor.Bar+52)*a.Scale);
            Check(current.GetPixel((int)(20*a.Scale),y)!=first.GetPixel((int)(20*a.Scale),y),"keep account tiles visible on refresh");
        }
        a.AccountBusy=false;
        data.weeklyResetsAt=DateTimeOffset.UtcNow.AddDays(5).ToUnixTimeSeconds();
        data.fiveHourRemaining=68.55;
        data.fiveHourResetsAt=DateTimeOffset.UtcNow.AddHours(3).ToUnixTimeSeconds();
        data.streak=2;
        foreach(int filter in new[]{Anchor.Week,Anchor.Month,Anchor.All}){
            Click(a,filter);
            Check(!a.WantsAccount&&!a.WantsRefresh,"date filter uses in-memory account data");
            string[] labels;
            var grid=Design.Grid(a,null,today,out labels,data.daily);
            Check(grid.Length==(filter==Anchor.All?182:filter==Anchor.Week?7:30),"one cell per day");
            Check(grid.Count(v=>v==0)==1&&grid.Count(v=>v==-2)>0&&grid.Max()==5000000000L,"absent, zero, 64-bit");
            var known=grid.Where(n=>n>=0).ToArray();
            Check(Design.AccountTotal(filter==Anchor.All,data.lifetime,known)==
                (filter==Anchor.All?6000000000m:5000000000m),"account totals exclude gaps and never add local use");
            Check(Design.AccountTotal(true,null,known)==5000000000m,"recorded dates without lifetime");
            a.Hot=Anchor.Cell+Array.IndexOf(grid,5000000000L);
            using(var image=Design.Render(a,new Reading(),local,false,false,data))Check(image.Width>=a.Panel.Width,"estimated daily cost");
            for(int i=0;i<grid.Length;i++)Check(a.Hit(Hit(a,i+Anchor.Cell))==i+Anchor.Cell,"account day target");
            a.Hot=Anchor.Cell+Array.IndexOf(grid,-2);
            using(var image=Design.Render(a,new Reading(),null,false,false,data))Check(image.Height>=a.Panel.Height,"account draw");
        }
        using(var image=Design.Render(a,new Reading(),null,true)){}
        using(var image=Design.Render(a,new Reading(),null,false,false,new AccountUsage{error="auth"})){}
        data.daily.Clear();
        Check(Design.AccountTotal(false,data.lifetime,new long[0])==null,"missing period is not zero");
        Check(Design.LocalComparison(local,data)==null,"missing official date is not zero");
        using(var image=Design.Render(a,new Reading(),null,false,false,data)){}
        Check(!a.ListTab&&!a.ModelTab,"summary without daily detail stays on account");
        Click(a,Anchor.Refresh);Check(a.WantsAccount&&!a.WantsRefresh,"account refresh isolated");
        a.AccountBusy=true;
        Click(a,Anchor.Local);Check(a.ListTab&&!a.IsAccount&&!a.WantsAccount&&!a.AccountBusy,"restore local tab");
        Click(a,Anchor.Account);Check(a.WantsAccount,"account tab requests a snapshot");
        var snapshot=new AccountUsage{ok=true,today=DateTime.Today.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)};
        Check(a.BeginAccount(100,false,snapshot),"first open must not show a previous panel");
        Click(a,Anchor.Local);Click(a,Anchor.Account);
        Check(!a.BeginAccount(500,true,null)&&!a.WantsAccount,"switching back joins pending account query");
        Click(a,Anchor.Local);Click(a,Anchor.Account);
        Check(!a.BeginAccount(3000,false,snapshot)&&!a.WantsAccount,"switching back reuses recent result");
        Click(a,Anchor.Refresh);
        Check(a.BeginAccount(4000,false,snapshot),"manual refresh bypasses reuse");
        Click(a,Anchor.Local);Click(a,Anchor.Account);
        Check(a.BeginAccount(34000,false,snapshot),"expired snapshot requires refresh");
        Click(a,Anchor.Local);Click(a,Anchor.Account);
        Check(a.BeginAccount(35000,false,new AccountUsage{ok=true,today="2000-01-01"}),"midnight invalidates result");
        Click(a,Anchor.Local);Click(a,Anchor.Account);
        Check(a.BeginAccount(36000,false,new AccountUsage{error="auth"}),"retry failed read");
        Click(a,Anchor.Back);
        a.Mode=View.History;Click(a,Anchor.Account);
        Check(!a.BeginAccount(37000,true,snapshot)&&a.WantsAccount,"previous panel still pending");
        Check(a.BeginAccount(38000,false,snapshot),"discard prior panel response");
        Click(a,Anchor.Local);Click(a,Anchor.Sessions);
    }
    static void Save(string name,Anchor a,Reading d,History h) {
        using(var pic=Design.Render(a,d,h,false))pic.Save(name+".png",ImageFormat.Png);
    }
    static void CheckWarmStart(Anchor a,Reading d,History h){
        var file=Path.GetFullPath("test-history-v1.json");
        File.WriteAllText(file,"{");
        Check(new HistoryState(file).Current==null,"truncated preview");
        File.WriteAllText(file,"{\"ok\":true}");
        Check(new HistoryState(file).Current==null,"incomplete preview");
        var serialize=new JavaScriptSerializer();
        var old=serialize.Deserialize<History>(serialize.Serialize(h));
        old.today=DateTime.Today.AddDays(-8).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        File.WriteAllText(file,serialize.Serialize(old));
        Check(new HistoryState(file).Current==null,"expired preview");
        old.today=h.today;
        old.hours[old.hours.Keys.First()]=new long[5];
        File.WriteAllText(file,serialize.Serialize(old));
        Check(new HistoryState(file).Current==null,"bad hourly data");
        using(var pic=Design.Render(a,d,null,true))pic.Save("initial.png",ImageFormat.Png);
        HistoryState.Save(file,h);
        var sw=Stopwatch.StartNew();
        var cache=new HistoryState(file);
        var preview=cache.Current;
        Check(!cache.Live&&!cache.Failed&&preview!=null&&preview.ok,"restore before worker");
        Check(preview.periods["all"].tokens==h.periods["all"].tokens&&
              preview.periods["7"].sessions==h.periods["7"].sessions&&
              preview.daily.Count==182&&preview.hours.Count==30,"restore matches");
        using(var pic=Design.Render(a,d,preview,true)){
            sw.Stop();pic.Save("warm.png",ImageFormat.Png);
        }
        Console.WriteLine("Restored dashboard + first paint: "+sw.ElapsedMilliseconds+" ms");
        Click(a,Anchor.Week);
        using(var pic=Design.Render(a,d,preview,true))pic.Save("warm-week.png",ImageFormat.Png);
        Click(a,Anchor.All);Click(a,Anchor.Models);
        using(var pic=Design.Render(a,d,preview,true))pic.Save("warm-models.png",ImageFormat.Png);
        Click(a,Anchor.Overview);
        Check(cache.Accept(new History())&&cache.Failed&&cache.Current==preview,"failed refresh retained");
        using(var pic=Design.Render(a,d,cache.Current,false,cache.Failed))pic.Save("retry.png",ImageFormat.Png);
        Check(cache.Accept(h)&&cache.Live&&!cache.Failed&&cache.Current==h,"recovery");
        Check(!cache.Accept(h),"no duplicate processing");
        Check(cache.Accept(new History())&&cache.Failed&&cache.Current==h,"failure after live update");
        Check(new HistoryState(null).Current==null,"no cache");
        Console.WriteLine("Corrupt, expired, incomplete, restore, failure and retry OK");
    }
    static void CheckConversationClick(Rectangle area,float scale){
        var a=new Anchor{Mode=View.History,Tab=Anchor.Sessions,SessionRows=3,SessionCount=10};
        a.Update(area,scale,Point.Empty,100,false);
        const string one="00000000-0000-4000-8000-000000000001",two="00000000-0000-4000-8000-000000000002";
        var normal=new SessionRow{kind="user",title="same",threadId=one};
        var archive=new SessionRow{kind="user",title="same",threadId=two,archived=true};
        var agent=new SessionRow{kind="agent",title="same",threadId=one};
        var rows=new[]{normal,archive,agent};
        a.VisibleList=new SessionList{key=a.ListKey,rows=rows,total=10};
        int count=0;
        bool handled=false;
        string received=null;
        a.OpenThread=delegate(string uri){received=uri;count++;return handled;};
        Func<int,Point> row=i=>new Point(a.Panel.Left+(int)(390*a.Scale),a.Panel.Top+(int)((Anchor.Bar+82+i*34)*a.Scale));
        foreach(var invalid in new[]{null,"","../../foo",one+"?query=a",one+"\n",Guid.Empty.ToString("D"),"https://example.org/"}){
            normal.threadId=invalid;a.Press(row(0));a.Release(row(0));
        }
        normal.threadId=one;
        Check(a.LinkAt(Anchor.Row)=="codex://threads/"+one,"normal row link");
        Check(a.LinkAt(Anchor.Row+2)==null&&a.LinkAt(Anchor.Row+3)==null,"background and unused row");
        a.Press(row(2));a.Release(row(2));
        a.Press(row(0));a.Release(row(1));
        a.Press(row(1));a.Cancel();a.Release(row(1));
        a.Press(row(1));rows[1]=normal;a.Release(row(1));rows[1]=archive;
        a.Press(row(1));a.Wheel(Center(a.Panel),-120);a.Release(row(1));
        a.Press(row(1));a.Release(row(1));
        Check(a.Page==1&&count==0,"changed page / changed thread / invalid click");
        a.Wheel(Center(a.Panel),120);
        a.Press(row(0));a.Release(row(0));
        Check(count==1&&received=="codex://threads/"+one&&a.OpenFailed&&a.ListTab&&a.Pinned,"failed launch keeps list");
        handled=true;
        a.Press(row(1));a.Release(row(1));a.Release(row(1));
        Check(count==2&&received=="codex://threads/"+two&&a.Mode==View.Closed&&!a.OpenFailed,"archived click, same title, only once");
    }
    static void CheckListCache(){
        var today=DateTime.Today;
        var h=new History{ok=true,today=today.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),stamp="12:00",
            daily=Enumerable.Range(0,182).ToDictionary(i=>i.ToString(),i=>0L),
            hours=Enumerable.Range(0,30).ToDictionary(i=>i.ToString(),i=>new long[24]),
            periods=new[]{"all","30","7"}.ToDictionary(k=>k,k=>new Summary{models=new ModelInfo[0]})};
        var page=new SessionList{key="all recent user 0",total=1,rows=new[]{new SessionRow{
            title="private-session-marker",threadId="00000000-0000-4000-8000-000000000001",updated="2026-01-01 09:10",kind="user",tokens=15000,cost=.13}}};
        h.listing=page;
        var raw=new JavaScriptSerializer().Serialize(h);
        Check(raw.Contains("private-session-marker"),"wire includes visible page");
        var path=Path.Combine(Path.GetTempPath(),"meter-cache-"+Guid.NewGuid().ToString("N")+".json");
        try {
            HistoryState.Save(path,h);
            var cached=File.ReadAllText(path);
            Check(!cached.Contains("private-session-marker")&&!cached.Contains("threadId")&&!cached.Contains(page.rows[0].threadId),"no disk session data");
            var state=new HistoryState(path);
            Check(state.Current!=null&&state.Current.listing==null,"cache still valid");
        }finally{if(File.Exists(path))File.Delete(path);}
        Console.WriteLine("List navigation, sort, scope and cache privacy OK");
    }
    [STAThread]static void Main(string[] args){try{Run(args);}catch(Exception e){Console.WriteLine(e.GetType().Name); Console.WriteLine(e.Message);Environment.ExitCode=1;}}
    static void Run(string[] args){
        Application.EnableVisualStyles();
        CheckRemaining();
        Console.WriteLine("Context remaining, rounding, invalid readings and local quota reset times OK");
        foreach(float s in new float[]{1,1.25f,1.5f,2})Layout(new Rectangle(-1300,340,1280,970),s);
        Layout(new Rectangle(5,50,348,322),1);
        Console.WriteLine("Compaction count, precision, missing sides, paging, layout and footer hit tests OK");
        Console.WriteLine("DPI, position, direct click, hover-to-pin, dismissal, history link, back from heatmap/models and heatmap targets OK");
        Check(Design.Money(.121724,0)=="¥0.8156"&&Design.Money(1,0)=="¥6.7004","CNY rate");
        Check(Design.Money(11.7389,0)=="¥78.6553"&&Design.Money(0,0)=="¥0.0000","CNY format");
        Check(Design.Money(null,1)=="未计价"&&Design.Money(.000001,0)=="<¥0.0001","CNY missing and small");
        Check(Design.Money(1000,1)=="¥6,700.4000+","CNY partial pricing");
        Console.WriteLine("Currency display, missing rates and rounding OK");
        CheckListCache();
        Console.WriteLine("Account/local switching, sparse days, period controls and refresh isolation OK");
        if(args.Length==1&&args[0]=="--layout")return;
        var d=new Reading{ok=true,model="gpt-6.3-astra",source="id",at="14:32:34",calls=177,used=187700,capacity=258400,
            ctxFresh=9600,ctxRead=177900,ctxOutput=200,duration=956.1,tokens=21008647,fresh=177900,read=20780647,write=0,output=50100,cost=11.7389,hit=99.15,tps=52.4,first=2.08,reasoning=9500};
        var a=new Anchor();
        var area=new Rectangle(0,0,1400,990);
        a.Update(area,1,Point.Empty,0,false);
        Save("badge",a,d,null);
        var pt=Center(a.Badge);
        a.Update(area,1,pt,1,false);a.Update(area,1,pt,200,false);
        Save("peek",a,d,null);
        foreach(string state in new[]{"switching","empty","missing","error"})
            Save(state,a,new Reading{state=state},null);
        Save("reference",a,new Reading{ok=true,model="gpt-6.3-astra",calls=1,used=13069,capacity=272000,
            ctxFresh=12803,ctxRead=0,ctxOutput=266,tokens=13069,fresh=3,read=0,write=12800,output=266,
            duration=9.6,cost=.121724,hit=0,tps=2463,first=9.5},null);
        using(var b=new Bubble(a)){
            var fg=Desktop.Foreground;
            Check((GetWindowLong(b.Handle,-20)&0x8080080)==0x8080080,"noactivate");
            Check(b.CursorAt(pt)==Cursors.Hand&&b.CursorAt(Center(a.Panel))==Cursors.Arrow,"cursor");
            Check(b.CursorAt(Hit(a,Anchor.Link))==Cursors.Hand,"popup cursor");
            Point off=new Point(-30000,-30000);
            using(var pic=Design.Render(a,d,null,false))Desktop.Paint(b.Handle,pic,off);
            Desktop.Position(b.Handle,off);Application.DoEvents();
            Check(IsWindowVisible(b.Handle)&&Desktop.Foreground==fg,"activation");
            Click(a,Anchor.BadgeId);a.Update(area,1,pt,800,false);
            Check(a.Mode==View.Session&&b.CursorAt(Hit(a,Anchor.Link))==Cursors.Hand,"pin from hover");
            Save("pinned",a,d,null);
            using(var pic=Design.Render(a,d,null,false))Desktop.Paint(b.Handle,pic,off);
            Box pinned;Check(GetWindowRect(b.Handle,out pinned)&&pinned.r-pinned.l==Anchor.PeekW,"session width");
            Check(File.ReadAllBytes("peek.png").SequenceEqual(File.ReadAllBytes("pinned.png")),"hover and pinned render must match");
            Click(a,Anchor.Link);a.Update(area,1,pt,825,false);
            Check(a.Mode==View.History,"link to statistics");
            Check(b.CursorAt(Hit(a,Anchor.Back))==Cursors.Hand,"back cursor");
            Check(b.CursorAt(Hit(a,Anchor.Month))==Cursors.Hand&&b.CursorAt(Hit(a,Anchor.Cell+3))==Cursors.Arrow,"cursor hover");
            using(var pic=Design.Render(a,d,null,true))Desktop.Paint(b.Handle,pic,off);
            Box box;Check(GetWindowRect(b.Handle,out box)&&box.r-box.l==Anchor.Width,"native size");
            Desktop.Hide(b.Handle);
            Console.WriteLine("Native window, no activation, link/hand and content/arrow OK");
        }
        History h=null;
        if(args.Length>0&&File.Exists("stats.json"))h=new JavaScriptSerializer().Deserialize<History>(File.ReadAllText("stats.json"));
        else using(var hist=new Reader<History>("history.py")){
            var watch=Stopwatch.StartNew();hist.Request("refresh");
            using(var now=new Reader<Reading>("meter_server.py")){
                foreach(var p in Process.GetProcessesByName("ChatGPT")){
                    using(p){
                        if(p.MainWindowHandle==IntPtr.Zero)continue;
                        now.Request(p.Id.ToString());
                        for(int i=0;i<200&&now.Busy;i++)Thread.Sleep(50);
                        var x=now.Current;
                        if(x!=null&&x.ok){
                            if(x.ctxFresh.HasValue)Check(x.ctxFresh+x.ctxRead+x.ctxOutput==x.used,"context breakdown");
                            var live=new Anchor();live.ObserveCompactions(x);live.Update(area,1,Point.Empty,0,false);
                            Click(live,Anchor.BadgeId);
                            live.Update(area,1,Point.Empty,1,false);
                            live.Update(area,1,Point.Empty,650,false);
                            Check(live.Mode==View.Session&&live.Pinned,"live click to session");
                            Save("live",live,x,null);
                        }
                        Console.WriteLine("Concurrent session worker status={0}, balanced={1}",x.ok,x.tokens==x.fresh+x.read+x.output+x.write);
                    }
                }
            }
            for(int i=0;i<1600&&hist.Busy;i++)Thread.Sleep(50);
            h=hist.Current;Check(h!=null&&h.ok,"history");
            Console.WriteLine("History loaded in "+watch.ElapsedMilliseconds+" ms; errors="+h.errors);
            File.WriteAllText("stats.json",new JavaScriptSerializer().Serialize(h));
        }
        CheckWarmStart(a,d,h);
        var today=DateTime.ParseExact(h.today,"yyyy-MM-dd",null);
        foreach(int filter in new int[]{Anchor.All,Anchor.Week,Anchor.Month}) {
            Click(a,filter);a.Update(area,1,pt,860,false);
            string[] labels;var cells=Design.Grid(a,h,today,out labels);
            if(filter!=Anchor.All)Check(cells.Sum()==h.periods[a.Period].tokens,"heat sum");
            Save("overview"+a.Period,a,d,h);
            if(filter==Anchor.All){
                a.Update(area,1,Hit(a,Anchor.Cell+78),915,false);
                Save("tile",a,d,h);
                Click(a,Anchor.Models);Save("models",a,d,h);Click(a,Anchor.Overview);
            }
        }
        Click(a,Anchor.All);
        a.Update(area,1.5f,Point.Empty,980,false);Save("large",a,d,h);
        a.Update(area,1,Point.Empty,990,false);
        var timer=Stopwatch.StartNew();
        for(int i=0;i<32;i++){
            a.Update(area,1,Hit(a,Anchor.Cell+i),1000+i,false);
            using(var pic=Design.Render(a,d,h,false)){}
        }
        Console.WriteLine("Mean dashboard paint "+(timer.Elapsed.TotalMilliseconds/32).ToString("F1")+" ms. Daily/hourly OK");
    }
}
