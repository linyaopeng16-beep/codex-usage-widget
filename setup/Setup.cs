// .NET Framework 4.8, C# 5. Use the compiler's default asInvoker manifest.
// csc /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ /out:CodexUsage.exe
//     /resource:payload.zip,package.zip /r:System.IO.Compression.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll Setup.cs AutoUpdateSettings.cs
// --test-install <absolute destination> runs only the extraction, with no UI or startup action.
// --update <PID> requires the running widget in the selected Codex home and a strictly newer payload.
// --auto-update <PID> also requires the local opt-in and exact pending version.
// Exit: 0 success, 2 occupied/ineligible, 3 bad arguments/path, 4 setup/preflight error, 5 launch error,
// 6 cancelled, 7 wrong PID, 8 rolled back, 9 incomplete rollback. SETUP_TEST suppresses completion UI in CI.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

internal static class Setup {
    const string Exe = @"widget\CodexUsageWidget.exe";
    static readonly Regex Device = new Regex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|CLOCK\$|(?:COM|LPT)[0-9¹²³])$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool CreateDirectory(string path, IntPtr attributes);

    static bool ValidPart(string name) {
        return name.Length != 0 && name.TrimEnd(' ','.') == name &&
            name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !Device.IsMatch(name.Split('.')[0].TrimEnd());
    }

    static string Destination(string value) {
        if(String.IsNullOrWhiteSpace(value)) throw new ArgumentException();
        value = value.Replace('/','\\').TrimEnd('\\');
        if(!Regex.IsMatch(value,@"^[A-Za-z]:\\")) throw new ArgumentException();
        foreach(string part in value.Substring(3).Split('\\'))
            if(!ValidPart(part)) throw new ArgumentException();
        if(new DriveInfo(value.Substring(0,3)).DriveType == DriveType.Network)
            throw new ArgumentException();
        return Path.GetFullPath(value);
    }

    static bool Exists(string path) {
        try { File.GetAttributes(path); return true; }
        catch(FileNotFoundException) { return false; }
        catch(DirectoryNotFoundException) { return false; }
    }

    static void VerifyParents(string parent) {
        for(DirectoryInfo d = new DirectoryInfo(parent); d != null; d = d.Parent) {
            if(!Exists(d.FullName)) continue;
            var flags = File.GetAttributes(d.FullName);
            if((flags & FileAttributes.ReparsePoint) != 0 || (flags & FileAttributes.Directory) == 0)
                throw new IOException("目标路径经过链接或文件，请使用本机普通目录。");
        }
    }

    static string Under(string root, string relative) {
        string path = Path.GetFullPath(Path.Combine(root,relative));
        if(!path.StartsWith(root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("文件路径超出安装目录。");
        return path;
    }

    static Dictionary<string,ZipArchiveEntry> CheckEntries(ZipArchive archive) {
        var files = new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(ZipArchiveEntry entry in archive.Entries) {
            string name = entry.FullName.Replace('/','\\');
            bool dir = name.EndsWith("\\", StringComparison.Ordinal);
            if(dir) name = name.Substring(0,name.Length-1);
            int kind = (entry.ExternalAttributes >> 16) & 0xf000;
            if((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
               (kind != 0 && kind != 0x8000 && kind != 0x4000))
                throw new InvalidDataException("载荷包含链接或特殊文件。");
            foreach(string part in name.Split('\\'))
                if(!ValidPart(part)) throw new InvalidDataException("载荷包含非法路径。");
            if(files.ContainsKey(name) || (!dir && directories.Contains(name)))
                throw new InvalidDataException("载荷存在重复路径。");
            for(string d = Path.GetDirectoryName(name); !String.IsNullOrEmpty(d); d = Path.GetDirectoryName(d)) {
                if(files.ContainsKey(d)) throw new InvalidDataException("载荷文件与目录重名。");
                directories.Add(d);
            }
            if(dir) directories.Add(name);
            else files.Add(name,entry);
        }
        return files;
    }

    // A legacy install is identified by its actual v1.1 layout, not just a folder name.
    static readonly string[] Required = {
        "SKILL.md", Exe, @"runtime\python.exe", @"scripts\usage_core.py", @"scripts\dashboard.py",
        @"scripts\rollout_reader.py", @"scripts\rates.json", @"widget\meter_server.py",
        @"widget\meter_route.py", @"widget\meter_data.py", @"widget\history.py", @"ui\panel.html"
    };
    static bool Same(string a,string b) {
        return String.Equals(Path.GetFullPath(a),Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
    }
    static Version ParseVersion(string text) {
        text = text.Trim();
        Version version;
        if(!Regex.IsMatch(text,@"^[0-9]+\.[0-9]+\.[0-9]+$") || !Version.TryParse(text,out version))
            throw new InvalidDataException("无法识别安装包版本。");
        return version;
    }
    static Version PayloadVersion(Dictionary<string,ZipArchiveEntry> files) {
        foreach(string item in Required)
            if(!files.ContainsKey(item) || files[item].Length == 0)
                throw new InvalidDataException("安装包缺少必要文件。");
        ZipArchiveEntry entry;
        if(!files.TryGetValue("VERSION",out entry) || entry.Length > 128)
            throw new InvalidDataException("安装包缺少有效的 VERSION。");
        using(var reader = new StreamReader(entry.Open(),Encoding.UTF8))
            return ParseVersion(reader.ReadToEnd());
    }
    static Version Installed(string dir) {
        try {
            VerifyParents(dir);
            bool legacy=!Exists(Under(dir,"VERSION")) && !Exists(Under(dir,"runtime")) &&
                !Exists(Under(dir,@"scripts\rollout_reader.py"));
            foreach(string item in Required) {
                string name=legacy && item==@"runtime\python.exe" ? @"widget\runtime.json" :
                    legacy && item==@"scripts\rollout_reader.py" ? @"scripts\rollouts.cjs" : item;
                string path = Under(dir,name);
                VerifyParents(Path.GetDirectoryName(path));
                var f = new FileInfo(path);
                if(!f.Exists || (f.Attributes & FileAttributes.ReparsePoint) != 0 || f.Length == 0) return null;
            }
            string skill = Under(dir,"SKILL.md");
            if(new FileInfo(skill).Length > 262144 || !Regex.IsMatch(File.ReadAllText(skill),
                @"\A---\r?\nname:[ \t]*token-usage[ \t]*\r?\n")) return null;
            string version = Under(dir,"VERSION");
            if(!Exists(version)) return legacy ? new Version(1,0,0) : new Version(1,1,0);
            if((File.GetAttributes(version) & (FileAttributes.Directory|FileAttributes.ReparsePoint)) != 0 ||
                new FileInfo(version).Length > 128) return null;
            return ParseVersion(File.ReadAllText(version));
        } catch(IOException) { return null; }
          catch(UnauthorizedAccessException) { return null; }
          catch(InvalidDataException) { return null; }
    }

    static string Extract(string parent,Dictionary<string,ZipArchiveEntry> files) {
        VerifyParents(parent);
        Directory.CreateDirectory(parent);
        VerifyParents(parent);
        string stage = Under(parent,".codex-usage-" + Guid.NewGuid().ToString("N"));
        if(!CreateDirectory(stage,IntPtr.Zero))
            throw new IOException("无法新建临时目录，请检查当前用户的写入权限。");
        foreach(var kv in files) {
            string file = Under(stage,kv.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            using(Stream source = kv.Value.Open())
            using(var output = new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                source.CopyTo(output);
                if(output.Length != kv.Value.Length) throw new InvalidDataException("文件解压不完整。");
            }
        }
        return stage;
    }

    static void Move(string root,string from,string to) {
        string prefix = Path.GetFullPath(root).TrimEnd('\\')+"\\";
        foreach(string path in new[]{from,to})
            if(!Path.GetFullPath(path).StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                throw new IOException("目录超出预期的安装位置。");
        // The widget's workers may need a moment to release files after WM_CLOSE.
        for(int i=0;;i++) {
            VerifyParents(from);
            VerifyParents(Path.GetDirectoryName(to));
            if(Exists(to)) throw new IOException("目标已存在，已保留原有目录。");
            try { Directory.Move(from,to); return; }
            catch(IOException) { if(i>=20) throw; }
            catch(UnauthorizedAccessException) { if(i>=20) throw; }
            System.Threading.Thread.Sleep(150);
        }
    }

    delegate bool WindowCallback(IntPtr hwnd,IntPtr extra);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback,IntPtr extra);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int max);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam);
    static bool WidgetWindow(IntPtr hwnd,int pid) {
        int owner;
        GetWindowThreadProcessId(hwnd,out owner);
        if(owner!=pid) return false;
        var caption = new StringBuilder(128);
        return GetWindowText(hwnd,caption,caption.Capacity)>0 && caption.ToString()=="Codex 用量挂件";
    }
    static bool Matches(Process p,string exe) {
        try {
            return !p.HasExited && Same(p.MainModule.FileName,exe);
        } catch(System.ComponentModel.Win32Exception) { return false; }
          catch(InvalidOperationException) { return false; }
    }
    static Process Running(string exe,int pid) {
        if(pid>0) {
            Process p;
            try { p = Process.GetProcessById(pid); }
            catch(ArgumentException) { return null; }
            if(Matches(p,exe)) return p;
            p.Dispose();
            return null;
        }
        foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe))) {
            if(Matches(p,exe)) return p;
            p.Dispose();
        }
        return null;
    }
    static void CloseWidget(Process p,string exe) {
        IntPtr window=IntPtr.Zero;
        EnumWindows(delegate(IntPtr hwnd,IntPtr arg) {
            if(!WidgetWindow(hwnd,p.Id)) return true;
            window=hwnd;
            return false;
        },IntPtr.Zero);
        if(window==IntPtr.Zero || !Matches(p,exe) || !WidgetWindow(window,p.Id) ||
           !PostMessage(window,0x10,IntPtr.Zero,IntPtr.Zero) || !p.WaitForExit(10000))
            throw new IOException("未能正常关闭原挂件。请先从挂件菜单退出，再运行安装器。");
    }
    static string DefaultHome {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex"); }
    }
    static void StartWidget(string folder,string home,bool preflight,bool waitForStartup) {
        string exe=Under(folder,Exe);
        var start=new ProcessStartInfo(exe,preflight ? "--self-test" : "") {
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(exe)
        };
        string standalone=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                       "CodexUsageWidget","standalone");
        if(Same(home,DefaultHome) || Same(home,standalone)) start.EnvironmentVariables.Remove("CODEX_HOME");
        else start.EnvironmentVariables["CODEX_HOME"]=home;
        using(Process p=Process.Start(start)) {
            if(p==null) throw new IOException("无法启动挂件。");
            if(preflight) {
                if(!p.WaitForExit(30000) || p.ExitCode!=0)
                    throw new IOException("新挂件自检未通过，原安装保持不变。");
            } else if(waitForStartup && p.WaitForExit(1500)) {
                throw new IOException("新挂件未能保持运行。");
            }
        }
    }
    static int Upgrade(string home,string target,int pid,Version old,Version next,bool automatic,
                       Dictionary<string,ZipArchiveEntry> files,out string message) {
        message="";
        string exe=Under(target,Exe);
        using(var running=Running(exe,pid)) {
            if(pid>0 && running==null) return 7;
            string archive=Under(home,"token-usage-backups");
            VerifyParents(archive);
            // Staging and retained backups are outside skills, so Codex cannot discover a duplicate.
            string stage=Extract(home,files);
            if(Installed(stage)!=next) throw new InvalidDataException("新版本内容与版本标记不一致。");
            StartWidget(stage,home,true,false);
            Directory.CreateDirectory(archive);
            VerifyParents(archive);
            string tag=DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
            string backup=Under(archive,"v"+old+"-"+tag);
            string failed=Under(archive,"failed-v"+next+"-"+tag);
            if(Exists(backup) || Exists(failed) || Installed(target)!=old)
                throw new IOException("原安装在准备期间发生变化，本次未升级。");
            // Recheck after preflight, before asking the old widget to close.
            if(automatic && !AutoUpdateSettings.Pending(target,next.ToString()))return 6;
            if(AutoUpdateSettings.Enabled(target))AutoUpdateSettings.SetEnabled(stage,true);
            // An in-app update may inherit the old widget's working directory.
            Environment.CurrentDirectory=home;
            bool stopped=false, saved=false, published=false;
            try {
                if(running!=null) {
                    CloseWidget(running,exe);
                    stopped=true;
                }
                Move(home,target,backup);
                saved=true;
                Move(home,stage,target);
                published=true;
                StartWidget(target,home,false,true);
                message="已升级至 "+next+"。旧版完整备份保存在\n"+backup;
                return 0;
            } catch(Exception ex) {
                if(!saved && !stopped) throw;
                try {
                    if(published) Move(home,target,failed);
                    if(saved) Move(home,backup,target);
                    if(stopped) StartWidget(target,home,false,true);
                    message=ex.Message+"\n已恢复原目录"+(stopped?"并重新启动原挂件。":"。");
                    return 8;
                } catch(Exception restore) {
                    message=ex.Message+"\n恢复未完成。"+restore.Message+
                        "\n原版本所在位置\n"+(Exists(backup)?backup:target);
                    return 9;
                }
            }
        }
    }

    static void Launch(string exe,string args) {
        using(Process p = Process.Start(new ProcessStartInfo(exe,args) {
            UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)
        })) { }
    }

    static int RunInstall(string target,int pid,bool testing,out string message,out bool settingsOnly,bool automatic=false) {
        settingsOnly=false;
        message="";
        bool present=Exists(target);
        if(testing && present || pid>0 && !present) return 2;
        Version old=present ? Installed(target) : null;
        if(present && old==null) {
            message="目标目录不是可识别的用量挂件，已保留原有文件。";
            return 2;
        }
        using(Stream embedded=Assembly.GetExecutingAssembly().GetManifestResourceStream("package.zip")) {
            if(embedded==null) throw new InvalidDataException("缺少内嵌安装包。");
            using(var archive=new ZipArchive(embedded,ZipArchiveMode.Read,false,Encoding.UTF8)) {
                var files=CheckEntries(archive);
                Version next=PayloadVersion(files);
                if(automatic && (pid<=0 || testing || !AutoUpdateSettings.Pending(target,next.ToString())))return 6;
                string parent=Path.GetDirectoryName(target);
                if(!present) {
                    string stage=Extract(parent,files);
                    if(Installed(stage)!=next) throw new InvalidDataException("无法校验解压后的内容。");
                    if(Exists(target)) return 2;
                    Move(parent,stage,target);
                    return 0;
                }
                if(next<=old) {
                    // A matching installer can change the launch preference without reinstalling.
                    if(next==old && pid==0 && !testing && SameWidget(target,files[Exe])) {
                        settingsOnly=true;
                        message="已安装 "+old+"，安装文件保持不变。\n可在下方调整随客户端启动和自动升级设置。";
                        return 2;
                    }
                    message="当前版本 "+old+"，安装包版本 "+next+"。\n只允许升级到更高版本，已保留原安装。";
                    return 2;
                }
                if(pid==0) {
                    using(var form=new Result(target,6,"从 "+old+" 升级至 "+next+"。将自动备份原目录，\n保留已有的登录启动设置和历史缓存。"))
                        if(form.ShowDialog()!=DialogResult.OK) return 6;
                }
                string home=Path.GetDirectoryName(parent);
                bool first;
                using(var guard=new System.Threading.Mutex(false,@"Local\CodexUsageWidget.Setup",out first)) {
                    if(!first) throw new IOException("另一个升级任务正在运行。");
                    return Upgrade(home,target,pid,old,next,automatic,files,out message);
                }
            }
        }
    }

    static bool SameWidget(string folder,ZipArchiveEntry entry) {
        using(var local=File.OpenRead(Under(folder,Exe)))
        using(var embedded=entry.Open())
        using(var sha=System.Security.Cryptography.SHA256.Create()) {
            return local.Length==entry.Length && Convert.ToBase64String(sha.ComputeHash(local))==
                   Convert.ToBase64String(sha.ComputeHash(embedded));
        }
    }

    [STAThread]
    static int Main(string[] args) {
        int pid=0;
        bool testing=args.Length==2 && args[0]=="--test-install";
        bool automatic=args.Length==2 && args[0]=="--auto-update";
        if(!testing && args.Length!=0 && (args.Length!=2 || (!automatic && args[0]!="--update") ||
            !Int32.TryParse(args[1],out pid) || pid<=0)) return 3;
        if(!testing) {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch(EntryPointNotFoundException) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
        }
        string target="", message="";
        bool settingsOnly=false;
        int code=3;
        try {
            string home=Environment.GetEnvironmentVariable("CODEX_HOME");
            if(String.IsNullOrWhiteSpace(home)) home=DefaultHome;
            target=Destination(testing?args[1]:Path.Combine(home,"skills","token-usage"));
            code=4;
            code=RunInstall(target,pid,testing,out message,out settingsOnly,automatic);
            if(code==0 && !testing && message=="") {
                code=5;
                StartWidget(target,Path.GetDirectoryName(Path.GetDirectoryName(target)),false,false);
                code=0;
            }
        } catch(Exception ex) {
            message=code==3?"请使用有效的本机绝对路径。":ex.Message;
        }
#if !SETUP_TEST
        // Before WM_CLOSE, the active widget reports failures itself. Afterwards this process must do it.
        if(testing || code==6 || (automatic && code==0) || (pid>0 && code!=0 && code!=8 && code!=9)) return code;
        if(code==3 || code==4 || code==8 || code==9) {
            MessageBox.Show(message,"安装未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        } else {
            using(var form=new Result(target,code,message,settingsOnly)) Application.Run(form);
        }
#endif
        return code;
    }

    // Windows reports the packaged desktop application under a stable identity
    // even when its display name or versioned install directory changes.
    internal sealed class ClientStartup {
        internal const string Name="Codex Meter - Start with Codex";
        const string Channel="Microsoft-Windows-AppModel-Runtime/Admin";
        const string Query="<QueryList><Query Id='0' Path='"+Channel+"'><Select Path='"+Channel+"'>"+
            "*[System[Provider[@Name='Microsoft-Windows-AppModel-Runtime'] and EventID=201] and "+
            "EventData[Data[@Name='ApplicationName']='OpenAI.Codex_2p2nqsd0c76g0!App']]</Select></Query></QueryList>";
        const int InteractiveToken=3, CreateOnly=2;
        readonly string folder,exe,name;
        readonly SecurityIdentifier user;
        readonly dynamic service,root;

        internal ClientStartup(string directory,string taskName) {
            folder=directory;
            exe=Under(folder,Exe);
            name=taskName;
            using(var identity=WindowsIdentity.GetCurrent()) user=identity.User;
            service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
            service.Connect();
            root=service.GetFolder(@"\");
        }

        bool OwnedByUser(string owner) {
            return user.Value==owner || user.Equals(new NTAccount(owner).Translate(typeof(SecurityIdentifier)));
        }

        dynamic Existing() {
            dynamic task;
            try { task=root.GetTask(name); }
            catch(FileNotFoundException) { return null; }
            catch(COMException ex) { if(ex.ErrorCode==unchecked((int)0x80070002)) return null; throw; }
            dynamic d=task.Definition;
            if(d.Principal.LogonType!=InteractiveToken || d.Principal.RunLevel!=0 ||
               !OwnedByUser((string)d.Principal.UserId) || d.Actions.Count!=1 || d.Triggers.Count!=1 ||
               d.Actions[1].Type!=0 || !String.IsNullOrEmpty((string)d.Actions[1].Arguments) ||
               !String.Equals((string)d.Actions[1].Path,exe,StringComparison.OrdinalIgnoreCase) ||
               !String.Equals((string)d.Actions[1].WorkingDirectory,Path.GetDirectoryName(exe),StringComparison.OrdinalIgnoreCase) ||
               d.Triggers[1].Type!=0 || !d.Triggers[1].Enabled || d.Triggers[1].Subscription!=Query)
                throw new InvalidDataException("同名任务与本次安装不匹配，已保留原任务。");
            return task;
        }

        internal bool? CurrentSetting {
            get { dynamic task=Existing(); return task==null ? (bool?)null : (bool)task.Enabled; }
        }
        internal bool Enabled { get { return CurrentSetting==true; } }

        internal void SetEnabled(bool enabled) {
            if(enabled && Installed(folder)==null)
                throw new IOException("挂件目录已变更，请检查安装位置。");
            dynamic task=Existing();
            if(task!=null) {
                // Also recognizes the original local task. Never redefine it.
                if(task.Enabled!=enabled) task.Enabled=enabled;
            } else if(enabled) {
                dynamic d=service.NewTask(0);
                d.RegistrationInfo.Description="当前用户打开 ChatGPT / Codex 桌面客户端时启动 Codex Meter。";
                d.Principal.UserId=user.Value;
                d.Principal.LogonType=InteractiveToken;
                d.Principal.RunLevel=0;
                d.Settings.Hidden=false;
                d.Settings.MultipleInstances=2; // Ignore a second launch while already running.
                d.Settings.ExecutionTimeLimit="PT0S";
                d.Settings.DisallowStartIfOnBatteries=false;
                d.Settings.StopIfGoingOnBatteries=false;
                dynamic trigger=d.Triggers.Create(0);
                trigger.Subscription=Query;
                trigger.Enabled=true;
                dynamic action=d.Actions.Create(0);
                action.Path=exe;
                action.WorkingDirectory=Path.GetDirectoryName(exe);
                root.RegisterTaskDefinition(name,d,CreateOnly,user.Value,null,InteractiveToken,null);
            }
            if(Enabled!=enabled) throw new IOException("请在任务计划程序中核对启动状态。");
        }
    }

    internal sealed class Result : Form {
        readonly string folder;
        readonly CheckBox startup,client,automatic;
        readonly ClientStartup launch;
        bool initiallyEnabled,initiallyAutomatic;
        public Result(string directory,int code,string message,bool settingsOnly=false,string taskName=ClientStartup.Name) {
            folder = directory;
            bool installed = code == 0 && message=="", upgraded = code == 0 && message!="", upgrading = code == 6;
            bool offer=installed || upgraded || settingsOnly;
            Color clay = Color.FromArgb(169,70,39);
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI",10);
            Text = "Codex 用量挂件";
            int buttons=offer ? (installed ? 350 : 323) : 258;
            ClientSize = new Size(490,offer ? buttons+64 : 326);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            BackColor = Color.FromArgb(251,249,244);
            ForeColor = Color.FromArgb(45,41,37);
            MaximizeBox = MinimizeBox = ShowIcon = false;
            AddText("CODEX    /    TOKEN USAGE",24,24,9,true,clay);
            AddText(installed ? "用量挂件已安装" : upgraded ? "用量挂件已升级" : settingsOnly ? "挂件启动与升级设置" :
                upgrading ? "升级用量挂件" : code == 2 ? "保留当前安装" : "安装完成，挂件未能启动",
                    56,46,19,true,ForeColor);
            AddText(installed ? "切回 Codex，在右下角悬停查看明细，单击即可固定。\n在新对话中输入 $token-usage 可查看用量看板。" :
                upgraded || upgrading || code == 2 ? message :
                "请在安装目录中打开 widget 文件夹，\n手动运行 CodexUsageWidget.exe。",
                112,58,10,false,ForeColor).AutoEllipsis=true;
            var path = AddText(directory,176,28,9,false,Color.FromArgb(101,94,88));
            path.AutoEllipsis = true;
            startup = new CheckBox { Text = "随 Windows 登录启动", AutoSize = true, Location = new Point(32,208), Visible = installed };
            Controls.Add(startup);
            if(offer) {
                client=new CheckBox { Text="随 ChatGPT / Codex 启动", AutoSize=true, Location=new Point(32,installed?235:208) };
                Controls.Add(client);
                string hint="通过 Windows 任务计划程序随打包版桌面客户端启动。";
                try {
                    launch=new ClientStartup(directory,taskName);
                    bool? existing=launch.CurrentSetting;
                    initiallyEnabled=existing==true;
                    client.Checked=existing??installed;
                } catch(Exception ex) {
                    client.Enabled=false;
                    hint=ex is InvalidDataException ? ex.Message : "无法读取任务计划程序。请手动启动或使用 Windows 登录启动。";
                }
                AddText(hint,client.Top+28,25,9,false,Color.FromArgb(101,94,88));
                automatic=new CheckBox { Text="自动升级", AutoSize=true, Location=new Point(32,client.Top+55) };
                Controls.Add(automatic);
                string updateHint="点「完成」保存设置。开启后将自动下载安装新版并重启挂件。";
                try {
                    initiallyAutomatic=AutoUpdateSettings.Enabled(folder);
                    automatic.Checked=installed || initiallyAutomatic;
                } catch(Exception) {
                    automatic.Enabled=false;
                    updateHint="无法读取自动升级设置。请在挂件中手动检查更新。";
                }
                AddText(updateHint,automatic.Top+28,25,9,false,Color.FromArgb(101,94,88));
            }
            var open = new Button { Text = "打开目录", FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(32,buttons,120,40),
                                    ForeColor = clay, Enabled = Directory.Exists(directory) };
            open.FlatAppearance.BorderSize = 0;
            open.Click += delegate {
                try { Launch(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+folder+"\""); }
                catch(Exception ex) { MessageBox.Show(this,ex.Message,"无法打开目录"); }
            };
            Controls.Add(open);
            var finish = new Button { Text = upgrading ? "一键升级" : "完成", FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(342,buttons,116,40),
                                      BackColor = clay, ForeColor = Color.White };
            finish.FlatAppearance.BorderSize = 0;
            finish.Click += delegate {
                if(upgrading) { DialogResult=DialogResult.OK; return; }
                if(client!=null && client.Enabled && client.Checked!=initiallyEnabled) {
                    try {
                        launch.SetEnabled(client.Checked);
                        initiallyEnabled=client.Checked;
                    } catch(Exception ex) {
                        MessageBox.Show(this,"挂件安装文件已保留。可手动启动或使用 Windows 登录启动。\n"+ex.Message,
                                        "未更改随客户端启动设置",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        client.Checked=initiallyEnabled;
                        return;
                    }
                }
                if(automatic!=null && automatic.Enabled && automatic.Checked!=initiallyAutomatic) {
                    try {
                        AutoUpdateSettings.SetEnabled(folder,automatic.Checked);
                        initiallyAutomatic=automatic.Checked;
                    } catch(Exception ex) {
                        MessageBox.Show(this,"请检查安装目录的写入权限。\n"+ex.Message,
                                        "无法保存自动升级设置",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        automatic.Checked=initiallyAutomatic;
                        return;
                    }
                }
                if(installed && startup.Checked) {
                    try { AddStartup(Path.Combine(folder,Exe)); }
                    catch(Exception ex) {
                        MessageBox.Show(this,ex.Message,"未设置登录启动",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        startup.Checked = false;
                        return;
                    }
                }
                Close();
            };
            Controls.Add(finish);
            if(!upgrading) AcceptButton = finish;
            else {
                var cancel = new Button {Text="取消", Bounds=new Rectangle(236,258,92,40),
                                         FlatStyle=FlatStyle.Flat, DialogResult=DialogResult.Cancel};
                cancel.FlatAppearance.BorderSize=0;
                Controls.Add(cancel);
                CancelButton=cancel;
            }
            ResumeLayout(false);
            PerformLayout();
        }
        Label AddText(string value,int y,int height,float size,bool bold,Color color) {
            var label = new Label { Text = value, Bounds = new Rectangle(32,y,426,height), UseMnemonic = false,
                Font = new Font(Font.FontFamily,size,bold?FontStyle.Bold:FontStyle.Regular), ForeColor = color };
            Controls.Add(label);
            return label;
        }
    }

    // Use the native shortcut object in memory. No shell scripts or registry edits.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ILink {
        void GetPath(); void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription();
        void GetWorkingDirectory();
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetArguments(); void SetArguments(); void GetHotkey(); void SetHotkey(); void GetShowCmd();
        void SetShowCmd(); void GetIconLocation(); void SetIconLocation(); void SetRelativePath(); void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }
    [ComImport, Guid("00000109-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPersistStream {
        void GetClassID(); void IsDirty(); void Load();
        void Save(IStream stream, [MarshalAs(UnmanagedType.Bool)] bool clearDirty);
    }
    [DllImport("ole32.dll", PreserveSig=false)]
    static extern void CreateStreamOnHGlobal(IntPtr memory, bool free, out IStream stream);
    static void AddStartup(string exe) {
        string dir = Environment.GetFolderPath(Environment.SpecialFolder.Startup,Environment.SpecialFolderOption.Create);
        string target = Path.Combine(Destination(dir),"CodexUsageWidget.lnk");
        if(Exists(target)) throw new IOException("已保留同名登录启动项。");
        object link = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
        IStream stream = null;
        try {
            ((ILink)link).SetPath(exe);
            ((ILink)link).SetWorkingDirectory(Path.GetDirectoryName(exe));
            CreateStreamOnHGlobal(IntPtr.Zero,true,out stream);
            ((IPersistStream)link).Save(stream,true);
            System.Runtime.InteropServices.ComTypes.STATSTG stats;
            stream.Stat(out stats,1);
            var bytes = new byte[checked((int)stats.cbSize)];
            stream.Seek(0,0,IntPtr.Zero);
            stream.Read(bytes,bytes.Length,IntPtr.Zero);
            using(var file = new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                file.Write(bytes,0,bytes.Length);
        } finally {
            if(stream != null) Marshal.ReleaseComObject(stream);
            Marshal.ReleaseComObject(link);
        }
    }
}
