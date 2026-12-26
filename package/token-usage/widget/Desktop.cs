using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Diagnostics;
using System.IO;

internal static class Desktop {
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L,T,R,B; }
    [StructLayout(LayoutKind.Sequential,Pack=1)] struct Blend { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Rect rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref Point pt);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder text,int size);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(
        IntPtr h, IntPtr dc, ref Point pos, ref Size size,IntPtr src,ref Point from,uint key,ref Blend blend,uint flags);
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,int flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int cmd);
    static IntPtr lastHost;
    static int lastPid;
    static bool lastOK;
    internal static Point Mouse { get { Point p; GetCursorPos(out p); return p; } }
    internal static IntPtr Foreground { get { return GetForegroundWindow(); } }

    // Query only the foreground top-level window; never change the host's state or focus.
    internal static bool Host(IntPtr h,out int pid,out Rectangle area,out float scale) {
        pid=0; area=Rectangle.Empty;scale=1;
        if(h==IntPtr.Zero || IsIconic(h) || !IsWindowVisible(h))return false;
        GetWindowThreadProcessId(h,out pid);
        if(pid<=0)return false;
        if(h!=lastHost || pid!=lastPid) {
            lastHost=h; lastPid=pid; lastOK=false;
            try {
                using(Process p=Process.GetProcessById(pid)) {
                    if(!String.Equals(p.ProcessName,"ChatGPT",StringComparison.OrdinalIgnoreCase) &&
                       !String.Equals(p.ProcessName,"Codex",StringComparison.OrdinalIgnoreCase))return false;
                    var name=new StringBuilder(128); GetClassName(h,name,name.Capacity);
                    if(!name.ToString().StartsWith("Chrome_WidgetWin_") && p.MainWindowHandle!=h)return false;
                    string exe=p.MainModule.FileName;
                    lastOK=exe.IndexOf(@"\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)>=0 ||
                           exe.IndexOf(@"\OpenAI.ChatGPT_",StringComparison.OrdinalIgnoreCase)>=0 ||
                           exe.IndexOf(@"\OpenAI\",StringComparison.OrdinalIgnoreCase)>=0 ||
                           exe.IndexOf(@"\Programs\Codex\",StringComparison.OrdinalIgnoreCase)>=0;
                }
            } catch(Win32Exception){return false;}catch(InvalidOperationException){return false;}catch(ArgumentException){return false;}
        }
        if(!lastOK)return false;
        Rect r; Point o=new Point(0,0);
        if(!GetClientRect(h,out r)||!ClientToScreen(h,ref o))return false;
        area=new Rectangle(o.X,o.Y,r.R-r.L,r.B-r.T);
        scale=Math.Max(1,GetDpiForWindow(h)/96f);
        if(area.Width<340*scale||area.Height<320*scale)return false;
        var screen=Screen.FromRectangle(area).WorkingArea;
        // Keep the anchor on the visible part of a partially off-screen window.
        var bottomRight=new Point(area.Right-5,area.Bottom-5);
        foreach(var monitor in Screen.AllScreens)
            if(monitor.WorkingArea.Contains(bottomRight)){screen=monitor.WorkingArea;break;}
        area=Rectangle.Intersect(area,screen);
        return area.Width>=255*scale && area.Height>=290*scale;
    }
    internal static bool OpenThread(string uri) {
        try {
            using(Process.Start(new ProcessStartInfo(uri){UseShellExecute=true,ErrorDialog=false})){}
            return true;
        } catch(Win32Exception){return false;}
          catch(InvalidOperationException){return false;}
    }
    internal static void Hide(IntPtr handle){ ShowWindow(handle,0); }
    internal static void Position(IntPtr handle,Point pos) {
        // SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER
        SetWindowPos(handle,new IntPtr(-1),pos.X,pos.Y,0,0,0x1|0x10|0x40|0x200);
    }
    internal static void Paint(IntPtr h,Bitmap art,Point pos) {
        var dc=GetDC(IntPtr.Zero);
        var mem=CreateCompatibleDC(dc);
        IntPtr bmp=IntPtr.Zero,old=IntPtr.Zero;
        try{
            bmp=art.GetHbitmap(Color.FromArgb(0));
            old=SelectObject(mem,bmp);
            Size size=art.Size;
            Point from=Point.Empty;
            var blend=new Blend{Alpha=255,Format=1};
            if(!UpdateLayeredWindow(h,dc,ref pos,ref size,mem,ref from,0,ref blend,2))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        } finally {
            if(old!=IntPtr.Zero)SelectObject(mem,old);
            if(bmp!=IntPtr.Zero)DeleteObject(bmp);
            DeleteDC(mem);ReleaseDC(IntPtr.Zero,dc);
        }
    }
}

internal enum View { Closed, Peek, Session, History }

internal sealed class Anchor {
    internal const int BadgeId=1, Link=2, Quit=3, Close=4, Overview=5, Models=6, All=7, Month=8, Week=9,
                       Refresh=10, Prev=11, Next=12, Back=13, UpdateId=14,
                       Sessions=15, Recent=16, ByToken=17, ByCost=18, Scope=19, Local=20, Account=21,
                       Older=22, Newer=23, Cell=100, Row=400;
    internal const int Bar=34, BadgeW=65,BadgeH=26,PeekW=268,PeekH=474,Width=480,Height=310+Bar,Gap=7,PageSize=6;
    internal Rectangle Badge, Panel;
    internal float Scale;
    internal View Mode;
    internal bool Pinned {get{return Mode==View.Session||Mode==View.History;}}
    internal bool SessionVisible {get{return Mode==View.Peek||Mode==View.Session;}}
    internal int Hot, Revision, Page, ModelCount;
    internal int Tab=Overview, SessionCount, SessionRows, Sort=Recent;
    internal bool IncludeBackground, WantsUpdate, InstallRequested;
    internal bool IsAccount, WantsAccount, AccountBusy;
    private long accountUntil=-1;
    internal bool BeginAccount(long now,bool busy,AccountUsage data){
        if(Mode!=View.History||!IsAccount||!WantsAccount)return false;
        if(busy){
            // Switching tabs can rejoin a query from this panel only.
            if(accountUntil>=0)WantsAccount=false;
            return false;
        }
        WantsAccount=false;
        if(now<accountUntil&&data!=null&&data.ok&&!data.partial&&
           data.today==DateTime.Today.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture))return false;
        accountUntil=now+30000;
        return true;
    }
    internal bool ModelTab {get{return !IsAccount&&Tab==Models;}}
    internal bool ListTab {get{return !IsAccount&&Tab==Sessions;}}
    internal int ItemCount {get{return ListTab?SessionCount:ModelCount;}}
    internal string ListKey {get{
        string order=Sort==Recent?"recent":Sort==ByToken?"tokens":"cost";
        return Period+" "+order+(IncludeBackground?" all ":" user ")+Page.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }}
    internal UpdateAgent.State UpdateStatus=new UpdateAgent.State("检查更新");
    internal bool HasOffer {get{return UpdateStatus.Version!=null;}}
    internal int CompactionCount {get;private set;}
    internal int CompactionIndex {get;private set;}
    internal int CompactionHeight {get{return CompactionCount>0?62:0;}}
    internal void ObserveCompactions(Reading data){
        // A recent-activity fallback is not necessarily the selected conversation.
        int count=data.ok&&data.source=="id"&&data.compactions!=null?data.compactions.Length:0;
        if(CompactionCount==count)return;
        CompactionCount=count;
        CompactionIndex=Math.Max(0,count-1);
        Cancel();Hot=0;Revision++;
    }
    internal int DetailHeight {get{return PeekH+CompactionHeight+(HasOffer?36:0);}}
    internal Rectangle UpdateButton {get{
        var b=HasOffer?new Rectangle(140,440,117,30):Button(UpdateId);
        b.Offset(0,CompactionHeight);return b;
    }}
    internal string Period="all";
    internal bool WantsRefresh, Quitting;
    private long enter=-1,leave=-1;
    private bool suppress,wasDown;
    private int pressed;
    private string pressedLink;
    internal SessionList VisibleList;
    internal Func<string,bool> OpenThread;
    internal bool OpenFailed;
    internal string LinkAt(int hit) {
        int i=hit-Row;
        if(i<0 || i>=SessionRows || Mode!=View.History || !ListTab ||
           VisibleList==null || VisibleList.key!=ListKey || VisibleList.rows==null ||
           i>=VisibleList.rows.Length || VisibleList.rows[i]==null)return null;
        return VisibleList.rows[i].ThreadLink;
    }
    private static int Px(int value,float s){return (int)Math.Ceiling(value*s);}
    internal Point Location {get{return Mode==View.Closed?Badge.Location:Panel.Location;}}
    internal Size Size {get{return new Size(Badge.Right-Location.X,Badge.Bottom-Location.Y);}}
    internal int Columns {get{return Period=="all"?26:IsAccount?(Period=="30"?10:7):Period=="30"?30:24;}}
    internal int Rows {get{return Period=="all"?7:IsAccount?(Period=="30"?3:1):Period=="30"?6:7;}}
    internal void Reset(){
        CompactionIndex=Math.Max(0,CompactionCount-1);
        accountUntil=-1;
        IsAccount=WantsAccount=AccountBusy=false;
        VisibleList=null;pressedLink=null;OpenFailed=false;
        enter=leave=-1;WantsUpdate=InstallRequested=false;Mode=View.Closed;Hot=pressed=0;suppress=wasDown=false;Revision++;
    }
    private void Collapse(){ Reset();suppress=true; }
    internal static Rectangle Button(int id) {
        switch(id) {
            case Link:return new Rectangle(6,436,100,36);
            case UpdateId:return new Rectangle(107,436,79,36);
            case Quit:return new Rectangle(187,436,77,36);
            case Close:return new Rectangle(446,7,26,26);
            case Back:return new Rectangle(7,7,86,26);
            case Local:return new Rectangle(158,7,82,26);
            case Account:return new Rectangle(240,7,82,26);
            case Older:return new Rectangle(168,146,25,28);
            case Newer:return new Rectangle(233,146,25,28);
            case Refresh:return new Rectangle(411,7,26,26);
            case Sessions:return new Rectangle(105,7,44,26);
            case Recent:return new Rectangle(12,38,208,26);
            case ByToken:return new Rectangle(221,38,119,26);
            case ByCost:return new Rectangle(342,38,126,26);
            case Scope:return new Rectangle(10,273,96,31);
            case Overview:return new Rectangle(11,7,44,26);
            case Models:return new Rectangle(58,7,44,26);
            case All:return new Rectangle(345,7,39,26);
            case Month:return new Rectangle(385,7,44,26);
            case Week:return new Rectangle(430,7,39,26);
            case Prev:return new Rectangle(349,273,30,31);
            case Next:return new Rectangle(441,273,29,31);
            default:return Rectangle.Empty;
        }
    }
    internal Rectangle Tile(int n){
        int col=n%Columns,row=n/Columns;
        int x=12+col*459/Columns,y=152+row*119/Rows;
        return new Rectangle(x,y,12+(col+1)*459/Columns-x-3,152+(row+1)*119/Rows-y-3);
    }
    internal int Hit(Point point) {
        if(Badge.Contains(point))return BadgeId;
        if(Mode==View.Closed || !Panel.Contains(point) || Scale<=0)return 0;
        Point p=new Point((int)((point.X-Panel.Left)/Scale),(int)((point.Y-Panel.Top)/Scale));
        if(SessionVisible){
            if(CompactionIndex>0&&Button(Older).Contains(p))return Older;
            if(CompactionIndex+1<CompactionCount&&Button(Newer).Contains(p))return Newer;
            if(UpdateButton.Contains(p)&&!UpdateStatus.Busy)return UpdateId;
            p.Y-=CompactionHeight;
            if(HasOffer)p.Y-=36;
            if(Button(Link).Contains(p))return Link;
            if(Button(Quit).Contains(p))return Quit;
            return 0;
        }
        if(Button(Back).Contains(p))return Back;
        if(Button(Local).Contains(p))return Local;
        if(Button(Account).Contains(p))return Account;
        if(Button(Refresh).Contains(p))return Refresh;
        if(Button(Close).Contains(p))return Close;
        // The history content, including its tabs, shares a translated origin with Dashboard.
        p.Y-=Bar;
        if(!IsAccount){
            if(Button(Sessions).Contains(p))return Sessions;
            if(Button(Overview).Contains(p))return Overview;
            if(Button(Models).Contains(p))return Models;
        }
        for(int id=All;id<=Week;id++)if(Button(id).Contains(p))return id;
        if(ListTab){
            for(int id=Recent;id<=Scope;id++)if(Button(id).Contains(p))return id;
            if(p.X>=12&&p.X<468&&p.Y>=65&&p.Y<65+SessionRows*34)return Row+(p.Y-65)/34;
        }
        if(ModelTab||ListTab){
            if(Page>0&&Button(Prev).Contains(p))return Prev;
            if((Page+1)*PageSize<ItemCount&&Button(Next).Contains(p))return Next;
        }else if(p.X>=12&&p.X<468&&p.Y>=152&&p.Y<268) {
            int col=((p.X-11)*Columns-1)/459,row=((p.Y-151)*Rows-1)/119;
            return Cell+row*Columns+col;
        }
        return 0;
    }
    internal bool Wheel(Point p,int delta){
        if(SessionVisible&&CompactionCount>1&&delta!=0&&Panel.Contains(p)&&
           p.Y-Panel.Y>=141*Scale&&p.Y-Panel.Y<(141+CompactionHeight)*Scale){
            int index=Math.Max(0,Math.Min(CompactionCount-1,CompactionIndex-Math.Sign(delta)));
            if(index!=CompactionIndex){CompactionIndex=index;Cancel();Hot=0;Revision++;}
            return true;
        }
        if(Mode!=View.History||!(ListTab||ModelTab)||!Panel.Contains(p)||delta==0)return false;
        int end=Math.Max(0,(ItemCount-1)/PageSize);
        int to=Math.Min(end,Math.Max(0,Page-Math.Sign(delta)));
        if(to!=Page){Page=to;Hot=0;Cancel();OpenFailed=false;Revision++;}
        return true;
    }
    internal void Press(Point p){pressed=Hit(p);pressedLink=LinkAt(pressed);}
    internal void Cancel(){pressed=0;pressedLink=null;}
    internal void Release(Point p){
        int id=pressed;
        string link=pressedLink;
        Cancel();
        if(id==0||id!=Hit(p))return;
        // A background refresh can reorder rows while the button is held.
        if(id>=Row){
            if(link==null || link!=LinkAt(id) || OpenThread==null)return;
            if(OpenThread(link))Collapse();
            else {OpenFailed=true;Revision++;}
            return;
        }
        OpenFailed=false;
        switch(id){
            case BadgeId:
                if(Pinned){Collapse();return;}
                Mode=View.Session;enter=leave=-1;wasDown=false;break;
            case Link:
                Mode=View.History;Tab=Overview;Page=0;enter=leave=-1;wasDown=false;break;
            case Back:
                accountUntil=-1;
                IsAccount=WantsAccount=AccountBusy=false;
                Mode=View.Session;Tab=Overview;Page=0;enter=leave=-1;wasDown=false;break;
            case UpdateId:
                if(!UpdateStatus.Busy){
                    InstallRequested=HasOffer;WantsUpdate=true;Mode=View.Session;
                    enter=leave=-1;wasDown=false;
                }
                break;
            case Quit: Quitting=true; break;
            case Older:CompactionIndex--;break;
            case Newer:CompactionIndex++;break;
            case Close: Collapse();return;
            case Local: IsAccount=WantsAccount=AccountBusy=false;break;
            case Account:
                if(!IsAccount){IsAccount=WantsAccount=true;VisibleList=null;}
                break;
            case Overview:case Models:case Sessions:Tab=id;Page=0;break;
            case Recent:case ByToken:case ByCost:Sort=id;Page=0;break;
            case Scope:IncludeBackground=!IncludeBackground;Page=0;break;
            case All:case Month:case Week:Period=id==All?"all":id==Month?"30":"7";Page=0;break;
            case Refresh:
                if(IsAccount){
                    // Coalesce clicks until a completed read has actually reached the screen.
                    if(AccountBusy||WantsAccount)return;
                    accountUntil=0;
                    WantsAccount=true;
                }else WantsRefresh=true;
                break;
            case Prev:Page=Math.Max(0,Page-1);break;
            case Next:if((Page+1)*PageSize<ItemCount)Page++;break;
            default:return;
        }
        Hot=0;Revision++;
    }
    internal void Update(Rectangle area,float dpi,Point cursor,long now,bool down) {
        float s=Math.Min(dpi,Math.Min((area.Width-20)/(float)Width,(area.Height-20)/(float)(Math.Max(Height,DetailHeight)+Gap+BadgeH)));
        // Keep the badge anchored at the same position across both panels.
        int right=area.Right-Px(13,dpi),bottom=area.Bottom-Px(9,dpi);
        int w=Px(BadgeW,s),h=Px(BadgeH,s);
        Badge=new Rectangle(right-w,bottom-h,w,h);
        if(!Badge.Contains(cursor))suppress=false;
        if(Mode==View.Closed) {
            if(!suppress&&Badge.Contains(cursor)){
                if(enter<0)enter=now;
                if(now-enter>=175){Mode=View.Peek;Revision++;}
            }else enter=-1;
        }
        int pw=Px(Mode==View.History?Width:PeekW,s),ph=Px(Mode==View.History?Height:DetailHeight,s);
        Panel=new Rectangle(right-pw,Badge.Top-Px(Gap,s)-ph,pw,ph);
        bool inside=Badge.Contains(cursor)||Panel.Contains(cursor);
        if(Mode==View.Peek){
            bool bridge=cursor.X>=Badge.Left&&cursor.X<right&&cursor.Y>=Panel.Bottom&&cursor.Y<Badge.Top;
            if(inside||bridge)leave=-1;
            else if(leave<0)leave=now;
            else if(now-leave>=225)Reset();
        } else if(Pinned && down && !wasDown && !inside)Reset();
        wasDown=down;
        float prior=Scale; Scale=s;
        int hot=Hit(cursor);
        if(hot!=Hot||prior!=s){Hot=hot;Revision++;}
    }
}

internal sealed class Bubble : NativeWindow, IDisposable {
    internal Action Quit, Changed;
    readonly Anchor anchor;
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    internal static bool ButtonDown { get {return (GetAsyncKeyState(1)&0x8000)!=0 || (GetAsyncKeyState(2)&0x8000)!=0;} }
    public Bubble(Anchor a){
        anchor=a;
        CreateHandle(new CreateParams{ Caption="Codex 用量挂件",Style=unchecked((int)0x80000000),
            ExStyle=0x80000|0x8000000|0x80,Width=1,Height=1 });
    }
    internal Cursor CursorAt(Point pt) {
        int id=anchor.Hit(pt);
        return (id>0&&id<Anchor.Cell)||anchor.LinkAt(id)!=null?Cursors.Hand:Cursors.Arrow;
    }
    protected override void WndProc(ref Message msg) {
        switch(msg.Msg){
            case 0x20: // WM_SETCURSOR. Set an explicit cursor over this window only.
                Cursor.Current=CursorAt(Desktop.Mouse);msg.Result=(IntPtr)1;return;
            case 0x21: msg.Result=(IntPtr)3;return;
            case 0x20A: // WM_MOUSEWHEEL
                if(anchor.Wheel(Desktop.Mouse,(short)(msg.WParam.ToInt64()>>16))){
                    if(Changed!=null)Changed();return;
                }
                break;
            case 0x201: anchor.Press(Desktop.Mouse);return;
            case 0x202:
                anchor.Release(Desktop.Mouse);
                if(anchor.Quitting){if(Quit!=null)Quit();}
                else if(Changed!=null)Changed();
                return;
            case 0x1F: case 0x215:anchor.Cancel();break;
            case 0x10: if(Quit!=null)Quit();return;
        }
        base.WndProc(ref msg);
    }
    public void Dispose(){if(Handle!=IntPtr.Zero)DestroyHandle();}
}
