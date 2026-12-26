using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

internal sealed class DeviceRow {
    public string name {get;set;}
    public bool local {get;set;}
    public string last {get;set;}
    public long today {get;set;}
    public long week {get;set;}
    public long month {get;set;}
    public long total {get;set;}
    public long Amount(string period){return period=="7"?week:period=="30"?month:total;}
}

internal sealed class DeviceUsage {
    public string status {get;set;}
    public string stamp {get;set;}
    public bool enabled {get;set;}
    public int errors {get;set;}
    public int skipped {get;set;}
    public int duplicates {get;set;}
    public DeviceRow[] devices {get;set;}
    public DeviceRow total {get;set;}
}

// Use the existing isolated worker transport. The picker is the only modal action.
internal sealed class DeviceSync : IDisposable {
    readonly Reader<DeviceUsage> worker=new Reader<DeviceUsage>("devices.py");
    int host;
    long next;
    public bool Busy {get{return worker.Busy;}}
    public DeviceUsage Current {get{return worker.Current;}}
    public void Poll(int pid,long now,Anchor a){
        if(pid>0)host=pid;
        if(host==0)return;
        bool request=a.IsDevices&&a.WantsDevices;
        if(request)a.WantsDevices=false;
        if(worker.Busy)return;
        if(!request&&(now<next||(Current!=null&&Current.status=="off")))return;
        next=now+20000;
        worker.Request("sync "+host);
    }
    public void Configure(int action,int pid,long now){
        if(worker.Busy)return;
        if(action==Anchor.Disconnect){
            worker.Request("stop");
        }else{
            using(var picker=new FolderBrowserDialog()){
                picker.Description="请在各台电脑选择同一个私有同步文件夹。将写入此账号的历史用量、时间和去重标记，请勿选择公开目录。";
                if(picker.ShowDialog()!=DialogResult.OK)return;
                string folder=Convert.ToBase64String(Encoding.UTF8.GetBytes(picker.SelectedPath));
                worker.Request("connect "+pid+" "+folder);
            }
        }
        next=now+20000;
    }
    public void Dispose(){worker.Dispose();}
}

internal static partial class Design {
    static void DevicesPanel(Graphics g,Anchor a,DeviceUsage d,bool loading){
        a.Linked=d!=null&&(d.enabled||d.status==null);
        a.DevicesBusy=loading;
        a.DeviceCount=d==null||d.devices==null||d.total==null?0:d.devices.Length;
        string status=d==null?null:d.status;
        var warn=C(0xFFCC90);
        if(a.Linked){
            Pill(g,a,Anchor.ChangeFolder,"更换目录",false);
            Pill(g,a,Anchor.Disconnect,"停止同步",false);
        }
        if(a.DeviceCount==0){
            string title="在多台电脑上汇总 Token 用量";
            string body="在每台电脑上选择同一个私有同步文件夹，例如 OneDrive。";
            if(loading){title="正在读取设备用量…";body="首次汇总需要几秒，可随时切换统计页。";}
            else if(status=="account"){title="请打开一条本地 Codex 对话";body="需要能确认账号归属的对话，再点"+(a.Linked?"右上角刷新。":"下方选择同步文件夹。");}
            else if(status=="changed"){title="当前对话属于其他账号或工作区";body="同步已暂停。请切回原账号，或选「更换目录」重新绑定。";}
            else if(status=="offline"||status=="folder"){title="同步目录不可用";body="请检查目录和写入权限，或重新选择私有同步文件夹。";}
            else if(status=="ready"){title="暂未找到可同步的用量记录";body="仅统计账号归属明确且有响应标识的记录。";}
            else if(status!="off"){title="暂时无法读取同步数据";body="请点击右上角刷新，或停止同步后重新选择目录。";}
            T(g,title,12,105,456,16,Ink,1);
            T(g,body,12,137,456,12.7f,Dim,1);
            if(!a.Linked&&!loading){
                var b=Anchor.Button(Anchor.ChooseFolder);
                Round(g,b.X,b.Y,b.Width,b.Height,7,a.Hot==Anchor.ChooseFolder?C(0x467CD5):C(0x3E5E91));
                T(g,"选择同步文件夹",b.X,b.Y+b.Height/2,b.Width,13.5f,Ink,1);
                T(g,"仅共享用量、时间和去重标记，不含聊天内容",12,243,456,12,Quiet,1);
            }
            return;
        }
        bool offline=status=="offline";
        string msg="每 20 秒检查  ·  "+a.DeviceCount+" 台设备  ·  合计已去重";
        if(d.errors>0)msg="有 "+Count(d.errors)+" 处异常，合计可能不完整";
        if(offline)msg="目录不可用，显示上次结果  ·  自动重试";
        T(g,msg,13,20,322,12.3f,offline||d.errors>0?warn:Dim);
        string range=a.Period=="all"?"累计":"近 "+a.Period+" 天";
        for(int i=0;i<2;i++){
            int x=12+230*i;
            Round(g,x,41,226,51,6,Tile);
            T(g,(i==0?"今日":range)+"合计 Token",x+10,55,204,12.4f,Dim);
            T(g,Count(i==0?d.total.today:d.total.Amount(a.Period)),x+10,77,205,17,Ink,0,Strong);
        }
        string[] labels={"设备","最近用量","今日 Token",range+" Token"};
        int[] left={14,123,214,342}, widths={105,84,118,124};
        for(int i=0;i<4;i++)T(g,labels[i],left[i],110,widths[i],12.1f,Dim,i==0?0:2);
        int pages=1+(a.DeviceCount-1)/Anchor.PageSize;
        a.Page=Math.Min(a.Page,pages-1);
        for(int j=0;j<Anchor.PageSize;j++){
            int n=a.Page*Anchor.PageSize+j;
            if(n>=a.DeviceCount)break;
            var item=d.devices[n];int y=134+j*25;
            if(j%2==0)Round(g,10,y-12,460,24,4,Line);
            T(g,(item.local?"本机 ":"设备 ")+item.name,left[0]+3,y,widths[0]-3,12.5f,item.local?Blue:Ink);
            T(g,item.last,left[1],y,widths[1],12,Dim,2,Latin);
            T(g,Count(item.today),left[2],y,widths[2],12.8f,Ink,2,Latin);
            T(g,Count(item.Amount(a.Period)),left[3],y,widths[3],12.8f,Ink,2,Latin);
        }
        if(a.DeviceCount<5&&!offline){
            string guidance=a.DeviceCount==1?"在另一台电脑打开「多设备统计」，选择同一个私有同步文件夹。":
                "各设备的记录可能重合，合计按响应标识只计算一次。";
            T(g,guidance,14,222,452,12.3f,Dim,1);
            if(d.skipped>0)T(g,"有 "+Count(d.skipped)+" 条本机历史记录缺少账号归属或响应标识，已跳过。",14,246,452,12,Quiet,1);
        }
        string note=d.skipped>0&&(offline||a.DeviceCount>=5)?"本机跳过 "+Count(d.skipped)+" 条":"";
        if(d.duplicates>0)note+=(note.Length>0?" · ":"")+"去重 "+Count(d.duplicates)+" 条";
        if(note.Length==0&&!offline)note="按本机日期汇总";
        if(note.Length>0)T(g,note,167,288,pages>1?177:295,11.8f,Dim,pages>1?1:2);
        if(pages>1)Pager(g,a,pages);
    }
}
