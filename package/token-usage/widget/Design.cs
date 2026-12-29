using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;

internal sealed class Compaction {
    public string at {get;set;}
    public double? before {get;set;}
    public double? after {get;set;}
}

internal sealed class Reading {
    public Compaction[] compactions {get;set;}
    public bool ok {get;set;}
    public string state {get;set;}
    public string source {get;set;}
    public string at {get;set;}
    public string model {get;set;}
    public long tokens {get;set;}
    public long fresh {get;set;}
    public long read {get;set;}
    public long write {get;set;}
    public long output {get;set;}
    public long reasoning {get;set;}
    public long calls {get;set;}
    public int unpriced {get;set;}
    public double? used {get;set;}
    public long? ctxFresh {get;set;}
    public long? ctxRead {get;set;}
    public long? ctxOutput {get;set;}
    public double? duration {get;set;}
    public double? capacity {get;set;}
    public double? cost {get;set;}
    public double? tps {get;set;}
    public double? hit {get;set;}
    public double? first {get;set;}
    public double? Fraction {
        get { return (ok && capacity > 0 && used >= 0 && !Double.IsInfinity(capacity.Value) && !Double.IsInfinity(used.Value)) ?
            (double?)Math.Min(1,used.Value/capacity.Value) : null; }
    }
    internal double? Remaining {
        get { return Fraction.HasValue ? (double?)Math.Max(0,capacity.Value-used.Value) : null; }
    }
}

internal sealed class ModelInfo {
    public string model {get;set;}
    public long tokens {get;set;}
    public long calls {get;set;}
    public double? hit {get;set;}
    public double? cost {get;set;}
    public int unpriced {get;set;}
}
internal sealed class Summary {
    public long tokens {get;set;}
    public long? pricedTokens {get;set;}
    public int sessions {get;set;}
    public long messages {get;set;}
    public int days {get;set;}
    public int? peak {get;set;}
    public long calls {get;set;}
    public double? hit {get;set;}
    public double? cost {get;set;}
    public int unpriced {get;set;}
    public ModelInfo[] models {get;set;}
}
internal sealed class SessionRow {
    public string title {get;set;}
    public bool archived {get;set;}
    public string threadId {get;set;}
    // Only this fixed local URI can ever be passed to the OS.
    internal string ThreadLink {
        get {
            Guid id;
            if(kind!="user" || threadId==null || threadId.Length!=36 ||
               !Guid.TryParseExact(threadId,"D",out id) || id==Guid.Empty)return null;
            return "codex://threads/"+id.ToString("D");
        }
    }
    public string updated {get;set;}
    public string kind {get;set;}
    public long tokens {get;set;}
    public double? cost {get;set;}
    public int unpriced {get;set;}
}
internal sealed class SessionList {
    public string key {get;set;}
    public int page {get;set;}
    public int total {get;set;}
    public long tokens {get;set;}
    public double? cost {get;set;}
    public int unpriced {get;set;}
    public SessionRow[] rows {get;set;}
}
internal sealed class AccountUsage {
    public bool ok {get;set;}
    public bool partial {get;set;}
    public string error {get;set;}
    public string stamp {get;set;}
    public string today {get;set;}
    public Dictionary<string,long> daily {get;set;}
    public long? lifetime {get;set;}
    public long? peak {get;set;}
    public int? streak {get;set;}
    public int? longest {get;set;}
    public double? weeklyRemaining {get;set;}
    public double? fiveHourRemaining {get;set;}
    public long? weeklyResetsAt {get;set;}
    public long? fiveHourResetsAt {get;set;}
}
internal sealed class History {
    public SessionList listing {get;set;}
    public bool ok {get;set;}
    public string stamp {get;set;}
    public string today {get;set;}
    public int errors {get;set;}
    public Dictionary<string,Summary> periods {get;set;}
    public Dictionary<string,long> daily {get;set;}
    public Dictionary<string,long[]> hours {get;set;}
}

internal static partial class Design {
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static readonly Color Ink=C(0xF3F3F4), Dim=C(0xABA3A5), Quiet=C(0xA69FA1), Blue=C(0xA3BDF1);
    static readonly Color Tile=C(0x484848), Line=C(0x3A3A3F), Base=C(0x28282B), Mid=C(0x3A3A3F);
    static readonly FontFamily Chinese=Face("Noto Sans SC Medium","Microsoft YaHei UI");
    static readonly FontFamily Latin=Face("Segoe UI Semibold","Segoe UI");
    static readonly FontFamily Strong=Face("Segoe UI","Arial");
    static readonly FontFamily Body=Face("Noto Sans SC","Microsoft YaHei UI");
    static FontFamily Face(string name,string fallback) {
        try{return new FontFamily(name);}catch(ArgumentException){return new FontFamily(fallback);}
    }
    static Color C(int h){return Color.FromArgb(255,(h>>16)&255,(h>>8)&255,h&255);}
    static string F(double n,string fmt){return n.ToString(fmt,Inv);}
    static string Count(long n){return n.ToString("N0",Inv);}
    static string Short(double n){
        if(n>=1e9)return F(n/1e9,"0.##")+"B";
        if(n>=1e6)return F(n/1e6,"0.##")+"M";
        if(n>=1e3)return F(n/1e3,"0.##")+"K";
        return F(n,"0");
    }
    internal static string Percent(double? f,bool remaining=false) {
        if(!f.HasValue)return "—";
        if(f>0&&f<.01)return remaining?">99%":"<1%";
        if(f>.99&&f<1)return remaining?"<1%":">99%";
        // Round once so used and remaining add up even at half-percent boundaries.
        double used=Math.Round(f.Value*100,MidpointRounding.AwayFromZero);
        return F(remaining?100-used:used,"0")+"%";
    }
    // China Foreign Exchange Trade System, USD/CNY central parity, 2026-12-25.
    // https://www.chinamoney.org.cn/english/ — keep the capture and history in USD.
    internal const decimal YuanPerDollar = 6.7004m;
    internal static string Money(double? dollars,int unpriced) {
        if(!dollars.HasValue)return "未计价";
        decimal yuan=(decimal)dollars.Value*YuanPerDollar;
        var text=yuan>0 && yuan<0.0001m ? "<¥0.0001" :
            "¥"+Decimal.Round(yuan,4,MidpointRounding.AwayFromZero).ToString("#,0.0000",Inv);
        return text+(unpriced>0?"+":"");
    }
    static Color Accent(Reading d){
        if(!d.Fraction.HasValue)return Quiet;
        return d.Fraction>=.9?C(0xFF9686):d.Fraction>=.7?C(0xF1BE72):C(0x80CD8E);
    }
    // Position the visible glyphs including Chinese ideographs and Latin numerals
    // by their ink bounds. Use the actual medium face rather than synthetic bold.
    static void T(Graphics g,string s,float x,float cy,float width,float size,Color c,
                  int align=0,FontFamily face=null){
        if(String.IsNullOrEmpty(s))s="—";
        using(var path=new GraphicsPath(FillMode.Winding))
        using(var b=new SolidBrush(c)){
            var style=ReferenceEquals(face,Strong)?FontStyle.Bold:FontStyle.Regular;
            path.AddString(s,face??Chinese,(int)style,size,PointF.Empty,StringFormat.GenericTypographic);
            RectangleF bounds=path.GetBounds();
            if(bounds.Width<=0)return;
            if(bounds.Width>width*1.15f && s.Length>4){
                int keep=Math.Max(2,(int)(s.Length*width/bounds.Width)-1);
                if(Char.IsHighSurrogate(s[keep-1]))keep--;
                T(g,s.Substring(0,keep)+"…",x,cy,width,size,c,align,face);return;
            }
            float f=Math.Min(1,width/bounds.Width);
            float start=x+(width-bounds.Width*f)*(align==1?.5f:align==2?1:0);
            using(var m=new Matrix(f,0,0,f,start-f*bounds.X,cy-f*(bounds.Y+bounds.Height/2))){
                path.Transform(m);g.FillPath(b,path);
            }
        }
    }
    static void Round(Graphics g,float x,float y,float w,float h,float r,Color color,Color? border=null){
        if(w<=0||h<=0)return;
        float a=Math.Min(r*2,Math.Min(w,h));
        using(var path=new GraphicsPath()){
            path.AddArc(x,y,a,a,180,90);path.AddArc(x+w-a,y,a,a,270,90);
            path.AddArc(x+w-a,y+h-a,a,a,0,90);path.AddArc(x,y+h-a,a,a,90,90);path.CloseFigure();
            using(var b=new SolidBrush(color))g.FillPath(b,path);
            if(border.HasValue)using(var p=new Pen(border.Value,1))g.DrawPath(p,path);
        }
    }
    static void Stroke(Graphics g,Color color,float thickness,params PointF[] points){
        using(var p=new Pen(color,thickness)){
            p.StartCap=p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
            g.DrawLines(p,points);
        }
    }
    static PointF P(float x,float y){return new PointF(x,y);}
    static void Rule(Graphics g,int x,int y,int w){using(var b=new SolidBrush(Line))g.FillRectangle(b,x,y,w,1);}
    static void Badge(Graphics g,Reading d,Anchor a){
        var ac=Accent(d);
        bool hover=a.Hot==Anchor.BadgeId||a.Pinned;
        Round(g,1,1,63,24,12,hover?C(0x333337):C(0x202023));
        using(var p=new Pen(C(0x505054),2.2f))g.DrawEllipse(p,9,6.5f,13,13);
        using(var p=new Pen(ac,2.35f)){
            p.StartCap=p.EndCap=LineCap.Round;
            g.DrawArc(p,9,6.5f,13,13,-90,d.Fraction.HasValue?Math.Max(4,(float)d.Fraction.Value*360):65);
        }
        if(a.HasOffer)Round(g,55,1,7,7,3.5f,Blue,C(0x202023));
        T(g,d.ok?Percent(d.Fraction):"···",26,13,32,13.5f,ac,1,Latin);
    }
    static string Compact(double n) {
        return n>=1e9?F(n/1e9,"0.#")+"B":n>=1e6?F(n/1e6,"0.#")+"M":n>=1000?F(n/1000,"0.#")+"K":F(n,"0");
    }
    static string Tok(long n){return Compact(n)+" tok";}
    static void Field(Graphics g,int x,int y,string label,string value,bool chinese=false) {
        T(g,label,x,y,116,12.2f,Dim,0,Body);
        T(g,value,x,y+19,116,15,Ink,0,chinese?Chinese:Strong);
    }
    static void Context(Graphics g,Reading d) {
        double? left=d.Remaining;
        int header=left.HasValue?17:23, bar=left.HasValue?52:43;
        T(g,"上下文已用",14,header,63,12.5f,Dim);
        T(g,Percent(d.Fraction),80,header,44,13.4f,Ink,0,Strong);
        string ratio=left.HasValue?"~"+Compact(d.used.Value)+" / "+Compact(d.capacity.Value):"—";
        T(g,ratio,125,header,129,13.3f,Ink,2,Strong);
        if(left.HasValue){
            T(g,"上下文剩余",14,38,63,12.5f,Dim);
            T(g,Percent(d.Fraction,true),80,38,44,13.4f,Accent(d),0,Strong);
            T(g,"~"+Compact(left.Value)+" tok",125,38,129,13.3f,Ink,2,Strong);
        }
        Round(g,14,bar,240,4,2,Mid);
        long?[] n={d.ctxFresh,d.ctxRead,d.ctxOutput};
        string[] names={"未命中输入","缓存读取","输出"};
        Color[] swatch={C(0xAEB1B7),C(0xAE90FC),C(0x548CFA)};
        bool usable=d.Fraction.HasValue&&n.All(v=>v.HasValue)&&n.Sum()==d.used;
        if(!usable&&d.Fraction>0)Round(g,14,bar,Math.Max(3,(float)d.Fraction.Value*240),4,2,Blue);
        double offset=0;
        for(int i=0;i<3;i++){
            int y=left.HasValue?75+23*i:71+24*i;
            if(usable&&n[i]>0){
                double w=240*n[i].Value/Math.Max(d.capacity.Value,d.used.Value);
                using(var b=new SolidBrush(swatch[i]))g.FillRectangle(b,14+(float)offset,bar,(float)w,4);
                offset+=w;
            }
            Round(g,14,y-4,8,8,1.6f,swatch[i]);
            T(g,names[i],28,y,118,12.5f,Dim);
            T(g,usable?"~"+Compact(n[i].Value):"—",143,y,111,13,Ink,2,Strong);
        }
        Rule(g,14,141,240);
    }
    internal static string ContextChange(Compaction entry){
        if(!entry.before.HasValue&&!entry.after.HasValue)return "缺少占用记录";
        Func<double?,string> percent=n=>n.HasValue?F(n.Value*100,"0.00")+"%":"—";
        return percent(entry.before)+" → "+percent(entry.after);
    }
    static void Compactions(Graphics g,Reading d,Anchor a){
        int index=a.CompactionIndex, count=a.CompactionCount;
        var entry=d.compactions[index];
        T(g,"上下文压缩记录",14,160,94,12.5f,Dim,0,Body);
        T(g,"共 "+Count(count)+" 次",112,160,count>1?54:142,12.4f,Ink,count>1?0:2);
        if(count>1){
            T(g,(index+1)+" / "+count,193,160,40,11.8f,Dim,1,Latin);
            for(int i=0;i<2;i++){
                int id=Anchor.Older+i,dir=i==0?-1:1;
                var b=Anchor.Button(id);
                bool enabled=index+dir>=0&&index+dir<count;
                bool hot=enabled&&a.Hot==id;
                if(hot)Round(g,b.X+1,b.Y+2,b.Width-2,b.Height-4,5,Mid);
                int x=b.X+b.Width/2;
                Stroke(g,hot?Blue:enabled?Ink:C(0x626267),1.5f,P(x-2*dir,156),P(x+2*dir,160),P(x-2*dir,164));
            }
        }
        T(g,entry.at,14,185,117,12.2f,Dim,0,Latin);
        T(g,ContextChange(entry),134,185,120,12.7f,Blue,2);
        Rule(g,14,141+a.CompactionHeight,240);
    }
    static void Peek(Graphics g,Reading d,Anchor a) {
        Round(g,1,1,Anchor.PeekW-2,a.DetailHeight-2,12,Base,C(0x343437));
        Context(g,d);
        if(a.CompactionHeight>0){
            Compactions(g,d,a);
            g.TranslateTransform(0,a.CompactionHeight);
        }
        T(g,d.source=="recent"?"最近活跃会话":"会话统计",14,162,108,12.5f,Dim);
        string status=d.state=="empty"?"此对话暂无用量记录":
                      d.state=="missing"?"未找到本机会话记录":
                      d.state=="error"?"读取失败，自动重试中":"正在读取会话…";
        T(g,d.ok?d.model:status,116,162,138,12.3f,d.ok?Quiet:Blue,2,d.ok?Latin:Chinese);
        string duration=d.duration.HasValue?F(d.duration.Value,"0.#")+" 秒":"—";
        string first=d.first.HasValue?F(d.first.Value,"0.##")+" 秒":"—";
        Field(g,14,189,"模型用时（估算）",duration,true);
        Field(g,138,189,"平均首字延迟",first,true);
        Field(g,14,232,"输出速度（TPS）",d.tps.HasValue?F(d.tps.Value,"0.#")+" tok/s":"—");
        Field(g,138,232,"累计 Token",d.ok?Short(d.tokens):"—");
        T(g,"Token 用量",14,282,104,12.4f,Dim);
        if(d.ok)T(g,"推理 "+Compact(d.reasoning)+" tok",117,282,137,11.7f,Quiet,2);
        Field(g,14,309,"费用（估算）",d.ok?Money(d.cost,d.unpriced):"—",!d.cost.HasValue);
        Field(g,138,309,"缓存命中",d.hit.HasValue?F(d.hit.Value,"0.##")+"%":"—");
        Field(g,14,352,"未缓存输入",d.ok?Tok(d.fresh):"—");
        Field(g,138,352,"缓存读取",d.ok?Tok(d.read):"—");
        Field(g,14,395,"缓存写入",d.ok?Tok(d.write):"—");
        Field(g,138,395,"输出",d.ok?Tok(d.output):"—");
        Rule(g,14,435,240);
        var u=a.UpdateStatus;
        bool over=a.Hot==Anchor.UpdateId;
        int foot=a.DetailHeight-a.CompactionHeight-19;
        if(a.HasOffer){
            T(g,"新版本  v"+u.Version,14,455,124,12.4f,Ink);
            Round(g,141,442,113,25,7,over?C(0x40587C):C(0x303F55));
            T(g,u.Label,141,454,113,12.2f,over?Ink:Blue,1);
            Rule(g,14,471,240);
        }
        T(g,"用量与热力图  ›",14,foot,93,12.2f,a.Hot==Anchor.Link?Ink:Dim);
        string version="v"+UpdateAgent.Local;
        string label=a.HasOffer?version:over&&u.Label=="检查更新"?version:u.Label;
        T(g,label,107,foot,79,12.2f,a.HasOffer?Quiet:over?Ink:Blue,1);
        T(g,"退出挂件",187,foot,67,12.2f,a.Hot==Anchor.Quit?C(0xFF9585):Quiet,2);
    }
    internal static Bitmap Render(Anchor a,Reading d,History hist,bool refreshing,bool failed=false,AccountUsage account=null){
        var image=new Bitmap(a.Size.Width,a.Size.Height,PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(image)){
            g.Clear(Color.Transparent);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.ScaleTransform(a.Scale,a.Scale);
            if(a.SessionVisible)Peek(g,d,a);
            if(a.Mode==View.History)Dashboard(g,a,hist,refreshing,failed,account);
            g.ResetTransform();
            g.TranslateTransform(a.Badge.X-a.Location.X,a.Badge.Y-a.Location.Y);
            g.ScaleTransform(a.Scale,a.Scale);
            Badge(g,d,a);
        }
        return image;
    }
}
