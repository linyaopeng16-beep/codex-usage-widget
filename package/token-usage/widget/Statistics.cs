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
    static void Dashboard(Graphics g,Anchor a,History h,bool updating,bool failed) {
        Round(g,1,1,Anchor.Width-2,Anchor.Height-2,10,C(0x303030));
        bool valid=h!=null&&h.ok&&h.periods!=null&&h.periods.ContainsKey(a.Period);
        if(a.Hot==Anchor.Back)Round(g,8,9,84,22,5,Mid);
        Color back=a.Hot==Anchor.Back?Ink:Blue;
        Stroke(g,back,1.5f,P(22,15),P(17,20),P(22,25));
        T(g,"返回明细",30,20,61,12.4f,back);
        Pill(g,a,Anchor.Overview,"概览",a.Tab==Anchor.Overview);
        Pill(g,a,Anchor.Models,"模型",a.ModelTab);
        Pill(g,a,Anchor.Sessions,"会话",a.ListTab);
        if(a.Hot==Anchor.Refresh)Round(g,241,9,24,22,5,Mid);
        Color rc=a.Hot==Anchor.Refresh||updating?Blue:Quiet;
        using(var pen=new Pen(rc,1.4f))g.DrawArc(pen,247.5f,14.5f,11,11,9,315);
        Stroke(g,rc,1.4f,P(254,17),P(258,17),P(258,13));
        string stamp=valid?(h.today==DateId(DateTime.Today)?h.stamp:h.today.Substring(5).Replace('-','/')):"";
        if(a.ListTab&&a.OpenFailed)T(g,"打开失败",269,20,55,11.8f,C(0xFFCC90));
        else if(updating)T(g,"更新中",269,20,55,11.8f,Quiet);
        else if(failed)T(g,"刷新失败",269,20,55,11.8f,C(0xFFCC90));
        else if(valid&&h.errors>0)T(g,h.errors+" 条异常",269,20,55,11.8f,C(0xFFCC90));
        else if(valid&&a.Hot==Anchor.Refresh)T(g,stamp,269,20,55,12,Dim);
        Pill(g,a,Anchor.All,"全部",a.Period=="all");
        Pill(g,a,Anchor.Month,"30 天",a.Period=="30");
        Pill(g,a,Anchor.Week,"7 天",a.Period=="7");
        if(a.Hot==Anchor.Close)Round(g,447,9,24,22,5,Mid);
        var xc=a.Hot==Anchor.Close?Ink:Quiet;
        Stroke(g,xc,1.45f,P(455,16),P(463,24));Stroke(g,xc,1.45f,P(455,24),P(463,16));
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
    internal static long[] Grid(Anchor a,History h,DateTime today,out string[] labels) {
        long[] values=new long[a.Rows*a.Columns];labels=new string[values.Length];
        int tail=(7-((int)today.DayOfWeek+6)%7-1);
        for(int r=0;r<a.Rows;r++)for(int c=0;c<a.Columns;c++){
            int i=r*a.Columns+c;
            if(a.Period=="all"){
                DateTime d=today.AddDays(tail-181+7*c+r);
                if(d>today){values[i]=-1;continue;}
                long n;h.daily.TryGetValue(DateId(d),out n);values[i]=n;labels[i]=Md(d);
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
        long highest=values.Max();
        int selected=a.Hot-Anchor.Cell;
        bool hover=selected>=0&&selected<values.Length&&values[selected]>=0;
        for(int i=0;i<values.Length;i++){
            if(values[i]<0)continue;
            var b=a.Tile(i);
            int band=values[i]==0?0:1+(int)(4.49*Math.Pow((double)values[i]/highest,.40));
            if(i==selected)Round(g,b.X-1,b.Y-1,b.Width+2,b.Height+2,4,Ink);
            Round(g,b.X,b.Y,b.Width,b.Height,3,Ramp[band]);
        }
        if(!hover)selected=Array.IndexOf(values,highest);
        string span=a.Period=="all"?"近 26 周":a.Period=="7"?"近 7 天":"近 30 天";
        string left=hover?labels[selected]:highest>0?span+"峰值  ·  "+labels[selected]:span+"暂无用量";
        T(g,left,12,288,261,12.4f,hover?Ink:Dim);
        T(g,Count(values[selected])+" Token",276,288,192,13.3f,hover?Blue:Dim,2,Latin);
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