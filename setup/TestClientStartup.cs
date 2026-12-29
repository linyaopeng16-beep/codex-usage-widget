using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

// Load the shipping assembly, including its actual embedded payload and dialogs.
// All files and the optional task target a disposable --test-install directory.
internal static class TestClientStartup {
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static string target,name,exe;
    static Type dialog;
    static void Check(bool ok,string message) {
        if(!ok)throw new Exception(message);
    }
    static void Dialog(int code,string message,bool settings,bool offered,bool enabled,
                       bool updates=false,Action<CheckBox,CheckBox> finishWith=null) {
        using(var form=(Form)Activator.CreateInstance(dialog,target,code,message,settings,name)) {
            form.PerformLayout();
            var box=(CheckBox)dialog.GetField("client",Hidden).GetValue(form);
            var update=(CheckBox)dialog.GetField("automatic",Hidden).GetValue(form);
            var login=(CheckBox)dialog.GetField("startup",Hidden).GetValue(form);
            Check(!login.Checked,"Windows sign-in must remain opt-in");
            Check((box!=null)==offered && (update!=null)==offered,"Unexpected install options");
            if(!offered)return;
            Check(box.Enabled && box.Checked==enabled,"Incorrect launch state");
            Check(update.Enabled && update.Checked==updates,"Incorrect automatic update state");
            foreach(var control in new[]{box,update})
                Check(control.Left+control.PreferredSize.Width<=form.ClientSize.Width,"Clipped option");
            var finish=form.Controls.OfType<Button>().First(b=>b.Text=="完成");
            Check(box.Bottom<update.Top && update.Bottom<finish.Top && finish.Bottom<form.ClientSize.Height,"Overlapping controls");
            if(finishWith!=null) {
                finishWith(box,update);
                // Invoke the shipping click handler without displaying a setup window.
                typeof(Button).GetMethod("OnClick",Hidden).Invoke(finish,new object[]{EventArgs.Empty});
            }
        }
    }
    static bool CanManage(Assembly installer) {
        var run=installer.GetType("Setup").GetMethod("RunInstall",BindingFlags.NonPublic|BindingFlags.Static);
        object[] args={target,0,false,"",false,false};
        Check((int)run.Invoke(null,args)==2,"Same version must not reinstall");
        return (bool)args[4];
    }

    static void Test(Assembly installer,bool register) {
        dialog=installer.GetType("Setup+Result",true);
        var policy=installer.GetType("Setup+ClientStartup",true);
        var ctor=policy.GetConstructors(Hidden).Single();
        var setting=ctor.Invoke(new object[]{target,name});
        var read=policy.GetProperty("Enabled",Hidden);
        var set=policy.GetMethod("SetEnabled",Hidden);
        Check(CanManage(installer),"Matching installer should allow changing the setting");
        Check(!(bool)read.GetValue(setting,null),"Unexpected prior task");
        Dialog(0,"",false,true,true,true);
        Dialog(0,"Upgraded",false,true,false);
        Dialog(6,"Preflight",false,false,false);
        Dialog(2,"Ineligible",false,false,false);
        Dialog(2,"Settings",true,true,false);
        Console.WriteLine("Fresh defaults, unchanged settings before Finish, legacy upgrade and preflight OK");
        if(!register)return;

        // The scheduled action only writes a marker next to this isolated copy.
        File.Copy(Assembly.GetExecutingAssembly().Location,exe,true);
        Check(!CanManage(installer),"Modified widget accepted");
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
        service.Connect();
        dynamic root=service.GetFolder(@"\");
        try {
            Dialog(0,"",false,true,true,true,(client,update)=>{ client.Checked=false; update.Checked=false; });
            Check(policy.GetProperty("CurrentSetting",Hidden).GetValue(setting,null)==null,"Opt-out created a task");
            Dialog(2,"Settings",true,true,false);
            Dialog(0,"",false,true,true,true,(client,update)=>{});
            dynamic task=root.GetTask(name);
            dynamic d=task.Definition;
            Check(d.Principal.LogonType==3 && d.Principal.RunLevel==0 && !d.Settings.Hidden,"Task permissions");
            Check(d.Settings.ExecutionTimeLimit=="PT0S" && !d.Settings.DisallowStartIfOnBatteries &&
                  !d.Settings.StopIfGoingOnBatteries,"Task limits");
            Check(d.Actions.Count==1 && d.Actions[1].Path==exe,"Wrong executable");
            string subscription=d.Triggers[1].Subscription;
            Check(d.Triggers.Count==1 && d.Triggers[1].Type==0 && subscription.Contains("EventID=201") &&
                  subscription.Contains("OpenAI.Codex_2p2nqsd0c76g0!App"),"Wrong launch event");
            Dialog(0,"Upgraded",false,true,true,true);
            Dialog(2,"Settings",true,true,true,true,(client,update)=>update.Checked=false);
            Dialog(2,"Settings",true,true,true);
            string xml=task.Xml;
            set.Invoke(setting,new object[]{true});
            Check(xml==root.GetTask(name).Xml,"Replaced an existing task");
            var other=ctor.Invoke(new object[]{target+"-other",name});
            bool refused=false;
            try { set.Invoke(other,new object[]{false}); }
            catch(TargetInvocationException ex){refused=ex.InnerException is InvalidDataException;}
            Check(refused && root.GetTask(name).Enabled,"Same-name task modified");
            task.Run(null);
            string marker=Path.Combine(Path.GetDirectoryName(exe),"ran");
            for(int i=0;i<100 && !File.Exists(marker);i++)Thread.Sleep(100);
            Check(File.Exists(marker),"No scheduled launch");
            Dialog(2,"Settings",true,true,true,false,(client,update)=>{ client.Checked=false; update.Checked=true; });
            Dialog(0,"Upgraded",false,true,false,true);
            Dialog(0,"",false,true,false,true);
            Dialog(2,"Settings",true,true,false,true);
            set.Invoke(setting,new object[]{true});
            Check((bool)read.GetValue(setting,null),"Re-enable failed");
            Console.WriteLine("Finish, opt-out, independent options, task action, upgrades, conflict and disabled-task preservation OK");
        } finally {
            foreach(dynamic task in root.GetTasks(1)) {
                if(task.Name!=name)continue;
                Check(task.Definition.Actions[1].Path==exe,"Unexpected task owner, retaining task");
                root.DeleteTask(name,0);
                break;
            }
            foreach(dynamic task in root.GetTasks(1)) Check(task.Name!=name,"Test task still present");
        }
    }

    [STAThread] static int Main(string[] args) {
        try {
            string here=AppDomain.CurrentDomain.BaseDirectory;
            if(args.Length==0 && Path.GetFileName(Assembly.GetExecutingAssembly().Location)=="CodexUsageWidget.exe") {
                File.WriteAllText(Path.Combine(here,"ran"),"ok");
                return 0;
            }
            Check(args.Length==2 && new DirectoryInfo(here).Name.StartsWith("meter-start-"),"Use VerifyClientStartup.ps1");
            target=Path.Combine(here,@"skills\token-usage");
            name="Codex Meter startup check "+Guid.NewGuid().ToString("N");
            exe=Path.Combine(target,@"widget\CodexUsageWidget.exe");
            Application.EnableVisualStyles();
            Test(Assembly.LoadFrom(args[0]),args[1]=="--test-registration");
            return 0;
        } catch(Exception ex) { Console.WriteLine(ex.GetBaseException());return 1; }
    }
}
