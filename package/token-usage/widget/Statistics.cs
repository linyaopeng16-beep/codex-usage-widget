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
        Pill(g,a,Anchor.Overview,"概览",!a.ModelTab);
        Pill(g,a,Anchor.Models,"模型",a.ModelTab);
        if(a.Hot==Anchor.Refresh)Round(g,195,9,24,22,5,Mid);
        Color rc=a.Hot==Anchor.Refresh||updating?Blue:Quiet;
        using(var pen=new Pen(rc,1.4f))g.DrawArc(pen,201.5f,14.5f,11,11,9,315);
        Stroke(g,rc,1.4f,P(208,17),P(212,17),P(212,13));
        string stamp=valid?(h.today==DateId(DateTime.Today)?h.stamp:h.today.Substring(5).Replace('-','/')):"";
        if(updating)T(g,valid?"更新中 · "+stamp:"更新中",224,20,102,11.8f,Quiet);
        else if(failed)T(g,valid?"刷新失败 · "+stamp:"刷新失败",224,20,102,11.8f,C(0xFFCC90));
        else if(valid&&h.errors>0)T(g,h.errors+" 条异常",224,20,102,12,C(0xFFCC90));
        else if(valid&&a.Hot==Anchor.Refresh)T(g,"更新于 "+stamp,224,20,102,12,Dim);
        Pill(g,a,Anchor.All,"全部",a.Period=="all");
        Pill(g,a,Anchor.Month,"30 天",a.Period=="30");
        Pill(g,a,Anchor.Week,"7 天",a.Period=="7");
        if(a.Hot==Anchor.Close)Round(g,447,9,24,22,5,Mid);
        var xc=a.Hot==Anchor.Close?Ink:Quiet;
        Stroke(g,xc,1.45f,P(455,16),P(463,24));Stroke(g,xc,1.45f,P(455,24),P(463,16));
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
        T(g,"费用合计  "+Money(p.cost,p.unpriced)+(p.unpriced!=0?"  ·  "+Count(p.unpriced)+" 次未计价":""),13,288,360,12.6f,Dim);
        T(g,(a.Page+1)+" / "+pages,407,288,39,13,Dim,1,Latin);
        for(int j=0;j<2;j++){
            int mid=j==0?398:455,dx=j==0?-1:1;
            bool enabled=j==0?a.Page>0:a.Page<pages-1;
            Color tint=!enabled?C(0x575A63):(a.Hot==Anchor.Prev+j?Blue:Ink);
            Stroke(g,tint,1.6f,P(mid-2*dx,284),P(mid+2*dx,288),P(mid-2*dx,292));
        }
    }
}