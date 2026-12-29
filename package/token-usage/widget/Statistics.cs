using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

internal static partial class Design {
    static readonly Color[] Ramp={C(0x484849),C(0x384F73),C(0x3E5E91),C(0x416BB3),C(0x467CD5),C(0x6A9AF0)};
    static string DateId(DateTime d){return d.ToString("yyyy-MM-dd",Inv);}
    static string Md(DateTime d){return d.ToString("M月d日",Inv);}
    static void Pill(Graphics g,Anchor a,int id,string name,bool selected) {
        var b=Anchor.Button(id);
        if(selected||a.Hot==id)
            Round(g,b.X+1,b.Y+2,b.Width-2,b.Height-4,5,selected?C(0x454546):Mid);
        T(g,name,b.X,b.Y+b.Height/2f,b.Width,12.3f,(selected||a.Hot==id)?Ink:Dim,1);
    }
    static string PeakHour(int? hour) {
        if(!hour.HasValue)return "—";
        int h=hour.Value;
        return (h<6?"凌晨 ":h<12?"上午 ":h==12?"中午 ":"下午 ")+((h+11)%12+1)+" 点";
    }
    static void Dashboard(Graphics g,Anchor a,History h,bool updating,bool failed,AccountUsage account) {
        Round(g,1,1,Anchor.Width-2,Anchor.Height-2,10,C(0x303030));
        bool valid=h!=null&&h.ok&&h.periods!=null&&h.periods.ContainsKey(a.Period);
        if(a.Hot==Anchor.Back)Round(g,8,9,84,22,5,Mid);
        Color back=a.Hot==Anchor.Back?Ink:Blue;
        Stroke(g,back,1.5f,P(22,15),P(17,20),P(22,25));
        T(g,"返回明细",30,20,61,12.4f,back);
        Round(g,158,7,164,26,7,Base);
        Pill(g,a,Anchor.Local,"本机统计",!a.IsAccount);
        Pill(g,a,Anchor.Account,"账号统计",a.IsAccount);
        if(a.Hot==Anchor.Refresh)Round(g,412,9,24,22,5,Mid);
        Color rc=a.Hot==Anchor.Refresh||updating?Blue:Quiet;
        using(var pen=new Pen(rc,1.4f))g.DrawArc(pen,418.5f,14.5f,11,11,9,315);
        Stroke(g,rc,1.4f,P(425,17),P(429,17),P(429,13));
        string stamp=valid?(h.today==DateId(DateTime.Today)?h.stamp:h.today.Substring(5).Replace('-','/')):"";
        if(updating)T(g,a.IsAccount&&account!=null&&account.partial?"读取额度":"更新中",331,20,73,11.8f,Quiet,2);
        else if(a.IsAccount){
            if(account!=null&&account.ok)T(g,"查询 "+account.stamp,331,20,73,12,Dim,2);
        }else if(a.ListTab&&a.OpenFailed)T(g,"打开失败",331,20,73,11.8f,C(0xFFCC90),2);
        else if(failed)T(g,"刷新失败",331,20,73,11.8f,C(0xFFCC90),2);
        else if(valid&&h.errors>0)T(g,h.errors+" 条异常",331,20,73,11.8f,C(0xFFCC90),2);
        else if(valid&&a.Hot==Anchor.Refresh)T(g,stamp,331,20,73,12,Dim,2);
        if(a.Hot==Anchor.Close)Round(g,447,9,24,22,5,Mid);
        var xc=a.Hot==Anchor.Close?Ink:Quiet;
        Stroke(g,xc,1.45f,P(455,16),P(463,24));Stroke(g,xc,1.45f,P(455,24),P(463,16));
        g.TranslateTransform(0,Anchor.Bar);
        Pill(g,a,Anchor.All,"全部",a.Period=="all");
        Pill(g,a,Anchor.Month,"30 天",a.Period=="30");
        Pill(g,a,Anchor.Week,"7 天",a.Period=="7");
        if(a.IsAccount){AccountPanel(g,a,account,updating,h);return;}
        Pill(g,a,Anchor.Overview,"概览",a.Tab==Anchor.Overview);
        Pill(g,a,Anchor.Models,"模型",a.ModelTab);
        Pill(g,a,Anchor.Sessions,"会话",a.ListTab);
        if(a.ListTab){
            var page=valid&&h.listing!=null&&h.listing.key==a.ListKey?h.listing:null;
            a.VisibleList=page;
            SessionsPanel(g,a,page,failed&&!updating);
            return;
        }
        bool waiting=updating||!failed;
        if(!valid&&a.ModelTab){
            a.ModelCount=0;
            T(g,waiting?"正在统计各模型用量":"暂时无法读取模型用量",12,156,456,15,Ink,1);
            T(g,waiting?"首次汇总需要几秒":"点击上方刷新按钮重试",12,184,456,13,Dim,1);
            return;
        }
        var p=valid?h.periods[a.Period]:null;
        a.ModelCount=valid?p.models.Length:0;
        if(a.ModelTab){ModelsPanel(g,a,p);return;}
        var top=valid?p.models.OrderByDescending(m=>m.calls).FirstOrDefault():null;
        string[] labels={"会话数","消息数","Token 总量","活跃天数","高峰时段","最常用模型"};
        string[] values=valid?new[]{Count(p.sessions),Count(p.messages),Compact(p.tokens),Count(p.days),
            PeakHour(p.peak),top==null?"—":top.model}:null;
        for(int i=0;i<6;i++) {
            int x=12+(i%3)*153,y=44+(i/3)*50;
            Round(g,x,y,150,46,5,Tile);
            T(g,labels[i],x+8,y+13,135,12.5f,Dim,0,Body);
            if(valid)T(g,values[i],x+8,y+33,134,i==5?14.1f:15,Ink,0,i==4?Chinese:i==5?Latin:Strong);
            else T(g,"—",x+8,y+33,134,15,Quiet);
        }
        if(valid)Heat(g,a,h,DateTime.ParseExact(h.today,"yyyy-MM-dd",Inv));
        else {
            for(int i=0;i<a.Rows*a.Columns;i++){
                var b=a.Tile(i);
                Round(g,b.X,b.Y,b.Width,b.Height,3,Ramp[0]);
            }
            T(g,waiting?"首次汇总需要几秒，完成后会自动显示":"未能读取用量，请点击上方刷新按钮重试",12,288,456,12.4f,Dim);
        }
    }
    internal static long? LocalComparison(History local,AccountUsage account){
        long device,reported;
        if(local==null||!local.ok||local.errors!=0||local.daily==null||account==null||!account.ok||
           account.daily==null||local.today!=account.today||String.IsNullOrEmpty(account.today)||
           !local.daily.TryGetValue(local.today,out device)||!account.daily.TryGetValue(account.today,out reported)||
           device<=reported)return null;
        return device;
    }
    // Account totals have no model or cache breakdown. Use the price of known
    // local tokens from this period, never the sum of the two usage counters.
    internal static double? AccountRate(History local,string today,string period) {
        Summary p;
        if(local==null||!local.ok||local.errors!=0||local.today!=today||local.periods==null||
           !local.periods.TryGetValue(period,out p)||p==null||!p.cost.HasValue)return null;
        long priced=p.pricedTokens??(p.unpriced==0?p.tokens:0);
        if(priced<=0||priced>p.tokens||p.cost.Value<0||Double.IsNaN(p.cost.Value)||Double.IsInfinity(p.cost.Value))return null;
        return p.cost.Value/priced;
    }
    internal static string AccountMoney(decimal tokens,double? rate) {
        if(tokens==0)return "¥0";
        if(!rate.HasValue)return "未计价";
        // Round the final account estimate only. Keep per-token rates at full precision.
        decimal yuan=(decimal)((double)tokens*rate.Value)*YuanPerDollar;
        return "¥"+Decimal.Round(yuan,0,MidpointRounding.AwayFromZero).ToString("N0",Inv);
    }
    internal static decimal? AccountTotal(bool all,long? lifetime,long[] known) {
        if(all&&lifetime.HasValue)return lifetime.Value;
        if(known.Length==0)return null;
        return known.Sum(n=>(decimal)n);
    }
    internal static string ResetTime(long? seconds,DateTimeOffset now) {
        if(!seconds.HasValue||seconds<=now.ToUnixTimeSeconds()||seconds>now.ToUnixTimeSeconds()+7*86400+60)return null;
        return DateTimeOffset.FromUnixTimeSeconds(seconds.Value).LocalDateTime.ToString("M/d HH:mm",Inv);
    }
    static void AccountPanel(Graphics g,Anchor a,AccountUsage data,bool loading,History local) {
        long? compare=LocalComparison(local,data);
        if(compare.HasValue)T(g,"官方数据非实时  ·  本机当日 "+Count(compare.Value)+" Token",13,20,322,12.2f,C(0xFFCC90));
        else T(g,"官方按日汇总  ·  非实时",13,20,313,12.3f,Dim);
        DateTime today;
        if(data==null||!data.ok||data.daily==null||
           !DateTime.TryParseExact(data.today,"yyyy-MM-dd",Inv,System.Globalization.DateTimeStyles.None,out today)){
            string message="暂时无法读取账号用量";
            switch(data==null?null:data.error){
                case "missing":message="未找到 Codex 客户端，请安装或更新桌面版";break;
                case "unsupported":message="当前客户端不支持账号统计，请更新 Codex";break;
                case "auth":message="请先在 Codex 中登录 ChatGPT 账号";break;
                case "timeout":message="账号查询超时，请检查网络";break;
            }
            T(g,loading?"正在读取账号用量…":message,12,149,456,15,Ink,1);
            T(g,loading?"查询中无需重复刷新，可随时切回本机统计":"点击右上角刷新重试，或切回本机统计",12,177,456,12.5f,Dim,1);
            return;
        }
        string[] labels;
        var values=Grid(a,null,today,out labels,data.daily);
        var known=values.Where(n=>n>=0).ToArray();
        bool all=a.Period=="all";
        double? rate=AccountRate(local,data.today,a.Period);
        decimal? total=AccountTotal(all,data.lifetime,known);
        long amount;
        var cards=new List<KeyValuePair<string,string>>();
        Action<string,string> add=(label,value)=>cards.Add(new KeyValuePair<string,string>(label,value));
        if(all&&data.lifetime.HasValue)add("累计 Token",Count(data.lifetime.Value));
        if(!all&&known.Length>0){
            string label=known.Length==values.Length?"近 "+a.Period+" 天 Token":"Token（有记录 "+known.Length+"/"+a.Period+" 天）";
            add(label,total.Value.ToString("N0",Inv));
        }
        if(data.daily.TryGetValue(data.today,out amount))add("官方 "+today.ToString("M/d",Inv)+" Token",Count(amount));
        if(all&&data.peak.HasValue)add("单日峰值",Count(data.peak.Value));
        else if(known.Length>0)add(all?"近 26 周单日峰值":"区间单日峰值",Count(known.Max()));
        var resets=new Dictionary<int,string>();
        var now=DateTimeOffset.Now;
        Action<string,double?,long?> quota=(label,remaining,at)=>{
            if(!remaining.HasValue)return;
            string time=ResetTime(at,now);
            if(time!=null)resets[cards.Count]=time;
            add(label,F(remaining.Value,"0.##")+"%");
        };
        quota("周额度剩余",data.weeklyRemaining,data.weeklyResetsAt);
        quota("5 小时额度剩余",data.fiveHourRemaining,data.fiveHourResetsAt);
        if(data.streak.HasValue)add("当前连续天数",Count(data.streak.Value));
        if(data.longest.HasValue&&cards.Count<6)add("最长连续天数",Count(data.longest.Value));
        int top=cards.Count<=3?cards.Count:(cards.Count+1)/2;
        int step=total.HasValue?42:50;
        int extra=cards.Count<=3?step:0;
        for(int i=0;i<cards.Count;i++){
            int cols=i<top?top:cards.Count-top;
            int w=459/cols,x=12+(i%top)*w,y=(total.HasValue?38:44)+(i<top?0:step);
            Round(g,x,y,w-3,step-4+extra,5,Tile);
            int titleY=y+(total.HasValue?10:13)+extra/2, valueY=y+(total.HasValue?28:33)+extra/2;
            string reset;
            bool timed=resets.TryGetValue(i,out reset);
            T(g,cards[i].Key,x+8,titleY,w-19-(timed?36:0),12.5f,Dim,0,Body);
            T(g,cards[i].Value,x+8,valueY,w-19-(timed?78:0),15,Ink,0,Strong);
            if(timed){
                T(g,"重置",x+w-43,titleY,32,12.2f,Dim,2,Body);
                T(g,reset,x+w-85,valueY,74,12.5f,Blue,2,Latin);
            }
        }
        if(total.HasValue){
            string scope=all?(data.lifetime.HasValue?"累计":"近 26 周有记录日"):
                (known.Length==values.Length?"近 "+a.Period+" 天":"有记录日");
            string cost=AccountMoney(total.Value,rate);
            bool priced=rate.HasValue||total.Value==0;
            T(g,scope+"费用（人民币估算）",13,135,171,12.3f,Dim);
            T(g,"按本机均价 · 非账单",185,135,125,11.8f,Quiet,1);
            T(g,cost,313,135,154,14,priced?Ink:Quiet,2,priced?Strong:Body);
        }
        if(known.Length==0){
            T(g,all?"官方暂未提供近期每日明细":"此时段暂无官方每日记录",12,196,456,14,Dim,1);
            return;
        }
        Heat(g,a,values,labels,rate);
    }
    internal static long[] Grid(Anchor a,History h,DateTime today,out string[] labels,Dictionary<string,long> account=null) {
        long[] values=new long[a.Rows*a.Columns];labels=new string[values.Length];
        int tail=(7-((int)today.DayOfWeek+6)%7-1);
        for(int r=0;r<a.Rows;r++)for(int c=0;c<a.Columns;c++){
            int i=r*a.Columns+c;
            if(a.Period=="all"||a.IsAccount){
                DateTime d=today.AddDays(a.Period=="all"?tail-181+7*c+r:i+1-values.Length);
                if(d>today){values[i]=-1;continue;}
                long n;
                if(a.IsAccount)values[i]=account.TryGetValue(DateId(d),out n)?n:-2;
                else {h.daily.TryGetValue(DateId(d),out n);values[i]=n;}
                labels[i]=Md(d);
            }else{
                bool week=a.Period=="7";
                DateTime d=today.AddDays(week?r-6:c-29);
                long[] hours;
                int begin=week?c:4*r,duration=week?1:4;
                if(h.hours.TryGetValue(DateId(d),out hours)){
                    for(int j=begin;j<begin+duration;j++)values[i]+=hours[j];
                }
                labels[i]=Md(d)+"  "+begin.ToString("00")+":00–"+(begin+duration).ToString("00")+":00";
            }
        }
        return values;
    }
    static void Heat(Graphics g,Anchor a,History h,DateTime today) {
        string[] labels;
        long[] values=Grid(a,h,today,out labels);
        Heat(g,a,values,labels);
    }
    static void Heat(Graphics g,Anchor a,long[] values,string[] labels,double? accountRate=null) {
        long highest=values.Max();
        int selected=a.Hot-Anchor.Cell;
        bool hover=selected>=0&&selected<values.Length&&values[selected]!=-1;
        for(int i=0;i<values.Length;i++){
            if(values[i]==-1)continue;
            var b=a.Tile(i);
            int band=values[i]<=0?0:1+(int)(4.49*Math.Pow((double)values[i]/highest,.40));
            if(i==selected)Round(g,b.X-1,b.Y-1,b.Width+2,b.Height+2,4,Ink);
            Round(g,b.X,b.Y,b.Width,b.Height,3,values[i]==-2?Mid:Ramp[band]);
            if(a.IsAccount&&a.Period!="all"){
                bool week=a.Period=="7";
                string day=labels[i].Replace("月","/").Replace("日","");
                Color text=values[i]==-2?Quiet:band==5?Base:Ink;
                T(g,day,b.X+1,b.Y+b.Height/2f-(week?12:0),b.Width-2,12,text,1,Latin);
                if(week&&values[i]>=0)T(g,Compact(values[i]),b.X+2,b.Y+b.Height/2f+11,b.Width-4,13,text,1,Strong);
            }
        }
        if(!hover)selected=Array.IndexOf(values,highest);
        string span=a.Period=="all"?"近 26 周":a.Period=="7"?"近 7 天":"近 30 天";
        string left=hover?labels[selected]:highest>0?span+"峰值  ·  "+labels[selected]:span+"暂无用量";
        if(a.IsAccount&&hover&&values[selected]>=0)left+="  ·  当日估算 "+AccountMoney(values[selected],accountRate);
        T(g,left,12,288,261,12.4f,hover?Ink:Dim);
        if(values[selected]==-2)T(g,"暂无官方记录",276,288,192,12.4f,Dim,2);
        else T(g,Count(values[selected])+" Token",276,288,192,13.3f,hover?Blue:Dim,2,Latin);
    }
    static void ModelsPanel(Graphics g,Anchor a,Summary p) {
        int pages=Math.Max(1,(p.models.Length+Anchor.PageSize-1)/Anchor.PageSize);
        a.Page=Math.Min(a.Page,pages-1);
        string[] cols={"模型","Token","命中率","费用（人民币估算）"};
        int[] x={13,175,265,346},w={157,82,73,121};
        for(int i=0;i<4;i++)T(g,cols[i],x[i],53,w[i],12.4f,Dim,i==0?0:2);
        if(p.models.Length==0)T(g,"这段时间没有用量记录",12,160,456,14,Dim,1);
        for(int j=0;j<Anchor.PageSize;j++) {
            int i=a.Page*Anchor.PageSize+j;if(i>=p.models.Length)break;
            var m=p.models[i];int y=79+j*34;
            string[] fields={m.model,Short(m.tokens),m.hit.HasValue?F(m.hit.Value,"0.##")+"%":"—",Money(m.cost,m.unpriced)};
            for(int col=0;col<4;col++){
                bool unpriced=col==3&&!m.cost.HasValue;
                T(g,fields[col],x[col],y,w[col],unpriced?12.5f:14.3f,col==1?Blue:unpriced?Quiet:Ink,col==0?0:2,unpriced?Body:Latin);
            }
            Round(g,13,y+12,152,2.8f,1.4f,C(0x484849));
            if(m.tokens>0)Round(g,13,y+12,Math.Max(3,152f*m.tokens/p.models[0].tokens),2.8f,1.4f,C(0x719FE8));
        }
        Rule(g,13,270,454);
        T(g,"费用合计  "+Money(p.cost,p.unpriced)+(p.unpriced!=0?"  ·  "+Count(p.unpriced)+" 次未计价":""),13,288,331,12.6f,Dim);
        Pager(g,a,pages);
    }
    static void Pager(Graphics g,Anchor a,int pages) {
        T(g,(a.Page+1)+" / "+pages,378,288,63,12.5f,Dim,1,Latin);
        for(int j=0;j<2;j++){
            int mid=j==0?364:455,dx=j==0?-1:1;
            bool enabled=j==0?a.Page>0:a.Page<pages-1;
            Color tint=!enabled?C(0x575A63):(a.Hot==Anchor.Prev+j?Blue:Ink);
            Stroke(g,tint,1.6f,P(mid-2*dx,284),P(mid+2*dx,288),P(mid-2*dx,292));
        }
    }
    static void SortHeader(Graphics g,Anchor a,int id,string name) {
        var b=Anchor.Button(id);
        bool active=a.Sort==id;
        Color color=active?Blue:a.Hot==id?Ink:Dim;
        if(a.Hot==id)Round(g,b.X,b.Y+2,b.Width,b.Height-4,4,Mid);
        bool left=id==Anchor.Recent;
        T(g,name,b.X+4,51,b.Width-22,12.3f,color,left?0:2);
        int x=left?119:b.Right-9;
        if(active){
            Stroke(g,color,1.25f,P(x,47),P(x,55));
            Stroke(g,color,1.25f,P(x-3,52),P(x,55),P(x+3,52));
        }else{
            Stroke(g,Quiet,1.25f,P(x-3,50),P(x,53),P(x+3,50));
        }
    }
    static void SessionsPanel(Graphics g,Anchor a,SessionList list,bool failed){
        SortHeader(g,a,Anchor.Recent,"会话 · 最近使用");
        SortHeader(g,a,Anchor.ByToken,"Token");
        SortHeader(g,a,Anchor.ByCost,"费用估算（元）");
        Rule(g,13,64,454);
        Rule(g,13,270,454);
        var toggle=a.IncludeBackground;
        Round(g,15,282,13,13,3,toggle?Blue:Mid,toggle?Blue:Quiet);
        if(toggle)Stroke(g,Base,1.6f,P(18,288),P(20,291),P(25,285));
        T(g,"含后台任务",34,288,71,12.1f,a.Hot==Anchor.Scope?Ink:Dim);
        a.SessionRows=0;
        if(list==null||list.rows==null){
            T(g,failed?"读取失败，请点击上方刷新按钮":"正在汇总会话用量…",12,166,456,14,Dim,1);
            return;
        }
        a.SessionCount=list.total;
        a.SessionRows=Math.Min(Anchor.PageSize,list.rows.Length);
        a.Page=list.page;
        if(a.SessionCount==0)T(g,"这段时间没有会话用量记录",12,166,456,14,Dim,1);
        int hover=a.Hot-Anchor.Row;
        for(int j=0;j<a.SessionRows;j++){
            var item=list.rows[j];
            if(item==null)continue;
            int y=65+34*j;
            if(j==hover)Round(g,9,y,462,34,5,Mid);
            string meta=item.updated;
            if(item.kind=="review")meta+=" · 自动审查";
            else if(item.kind=="agent")meta+=" · 子任务";
            else if(item.kind=="other")meta+=" · 其他";
            else if(item.archived)meta+=" · 已归档";
            if(item.cost.HasValue&&item.unpriced>0)meta+=" · 部分未计价";
            bool link=j==hover&&item.ThreadLink!=null;
            T(g,item.title,16,y+10,link?189:210,13.3f,link?Blue:Ink);
            if(link){
                Stroke(g,Blue,1.25f,P(209,y+15),P(217,y+7));
                Stroke(g,Blue,1.25f,P(210,y+7),P(217,y+7),P(217,y+14));
            }
            T(g,meta,16,y+25,210,10.8f,Quiet,0,Body);
            T(g,Count(item.tokens),229,y+17,108,13.8f,Blue,2,Latin);
            T(g,Money(item.cost,item.unpriced),342,y+17,122,item.cost.HasValue?13.8f:12.5f,
                item.cost.HasValue?Ink:Quiet,2,item.cost.HasValue?Latin:Body);
        }
        string total=Count(list.total)+" 个  ·  "+Short(list.tokens)+" Token  ·  "+Money(list.cost,list.unpriced);
        T(g,total,109,288,234,12.1f,Dim,1);
        Pager(g,a,Math.Max(1,(list.total+Anchor.PageSize-1)/Anchor.PageSize));
        if(hover>=0&&hover<a.SessionRows&&list.rows[hover]!=null){
            string text=list.rows[hover].title;
            if(!String.IsNullOrEmpty(text)&&text.Length>15){
                // Keep long titles local. Render the tooltip away from the hovered row.
                var indices=System.Globalization.StringInfo.ParseCombiningCharacters(text);
                int lines=(indices.Length+32)/33;
                int top=hover<3?65+34*(hover+1)+2:65+34*hover-lines*18-18;
                Round(g,10,top,460,lines*18+14,6,Base,C(0x55555B));
                for(int line=0;line<lines;line++){
                    int begin=indices[line*33];
                    int end=line+1==lines?text.Length:indices[(line+1)*33];
                    T(g,text.Substring(begin,end-begin),20,top+16+line*18,439,12.3f,Ink);
                }
            }
        }
    }
}
