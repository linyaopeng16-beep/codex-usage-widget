using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

// Offline replacement process for the upgrade integration test only.
internal sealed class ProbeNew : NativeWindow {
    protected override void WndProc(ref Message msg) {
        if(msg.Msg==16)Application.ExitThread();
        else base.WndProc(ref msg);
    }
    [STAThread]
    static int Main(string[] args) {
        string id=Environment.GetEnvironmentVariable("CODEX_UPGRADE_TEST");
        string root=Environment.GetEnvironmentVariable("CODEX_HOME");
        Guid guid;
        if(!Guid.TryParseExact(id,"N",out guid)||String.IsNullOrEmpty(root)||
           new DirectoryInfo(root).Parent.Name!=id)return 70;
        if(args.Length==1&&args[0]=="--self-test") {
            File.WriteAllText(Path.Combine(root,"preflight.ok"),id);return 0;
        }
        var window=new ProbeNew();
        window.CreateHandle(new CreateParams{Caption="Codex 用量挂件",Style=unchecked((int)0x80000000),
                          ExStyle=0x8080080,Width=1,Height=1});
        File.WriteAllText(Path.Combine(root,"started.pid"),Process.GetCurrentProcess().Id.ToString());
        Application.Run();
        GC.KeepAlive(window);return 0;
    }
}