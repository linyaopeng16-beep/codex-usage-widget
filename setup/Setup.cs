// .NET Framework 4.8, C# 5. Use the compiler's default asInvoker manifest.
// csc /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ /out:CodexUsage.exe
//     /resource:payload.zip,package.zip /r:System.IO.Compression.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll Setup.cs
// --test-install <absolute destination> runs only the extraction, with no UI or startup action.
// Exit codes: 0 installed, 2 destination occupied, 3 invalid arguments/path, 4 installation error, 5 launch error.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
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
        foreach(string name in new[]{ "SKILL.md", Exe, @"runtime\python.exe" })
            if(!files.ContainsKey(name) || files[name].Length <= 0)
                throw new InvalidDataException("安装包缺少必要文件。");
        return files;
    }

    static int Install(string target, out string stage) {
        stage = null;
        if(Exists(target)) return 2;
        string parent = Path.GetDirectoryName(target);
        VerifyParents(parent);
        using(Stream embedded = Assembly.GetExecutingAssembly().GetManifestResourceStream("package.zip")) {
            if(embedded == null) throw new InvalidDataException("缺少内嵌安装包。");
            using(var archive = new ZipArchive(embedded,ZipArchiveMode.Read,false,Encoding.UTF8)) {
                var files = CheckEntries(archive);
                Directory.CreateDirectory(parent);
                VerifyParents(parent);
                string path = Under(parent, ".codex-usage-" + Guid.NewGuid().ToString("N"));
                if(!CreateDirectory(path, IntPtr.Zero))
                    throw new IOException("无法新建临时目录，请检查当前用户的写入权限。");
                stage = path;
                foreach(var kv in files) {
                    string file = Under(stage,kv.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    using(Stream source = kv.Value.Open())
                    using(var output = new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                        source.CopyTo(output);
                        if(output.Length != kv.Value.Length) throw new InvalidDataException("文件解压不完整。");
                    }
                }
            }
        }
        // A single rename within the verified parent publishes all files at once.
        if(!String.Equals(parent, Path.GetDirectoryName(stage), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("临时目录不在目标目录旁。");
        VerifyParents(parent);
        if(Exists(target)) return 2;
        Directory.Move(stage, target);
        stage = null;
        return 0;
    }

    static void Launch(string exe,string args) {
        using(Process p = Process.Start(new ProcessStartInfo(exe,args) {
            UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)
        })) { }
    }

    [STAThread]
    static int Main(string[] args) {
        bool testing = args.Length > 0;
        if(testing && (args.Length != 2 || args[0] != "--test-install")) return 3;
        if(!testing) {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch(EntryPointNotFoundException) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
        }
        string target = null, stage = null, explanation = "";
        int code = 3;
        try {
            string home = Environment.GetEnvironmentVariable("CODEX_HOME");
            if(String.IsNullOrWhiteSpace(home))
                home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
            target = Destination(testing ? args[1] : Path.Combine(home,"skills","token-usage"));
            code = 4;
            code = Install(target, out stage);
            if(code == 0 && !testing) {
                code = 5;
                Launch(Path.Combine(target,Exe),"");
                code = 0;
            }
        } catch(Exception ex) {
            explanation = code == 3 ? "请使用有效的本机绝对路径。" : ex.Message;
        }
        if(testing) return code;
        if(code == 3 || code == 4) {
            if(stage != null) explanation += "\n临时文件保留在\n" + stage;
            MessageBox.Show(explanation,"安装未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        } else {
            using(var form = new Result(target,code)) Application.Run(form);
        }
        return code;
    }

    sealed class Result : Form {
        readonly string folder;
        readonly CheckBox startup;
        public Result(string directory,int code) {
            folder = directory;
            bool installed = code == 0;
            Color clay = Color.FromArgb(169,70,39);
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI",10);
            Text = "Codex 用量挂件";
            ClientSize = new Size(490,326);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            BackColor = Color.FromArgb(251,249,244);
            ForeColor = Color.FromArgb(45,41,37);
            MaximizeBox = MinimizeBox = ShowIcon = false;
            AddText("CODEX    /    TOKEN USAGE",24,24,9,true,clay);
            AddText(installed ? "用量挂件已安装" : code == 2 ? "安装目录已存在" : "安装完成，挂件未能启动",
                    56,46,19,true,ForeColor);
            AddText(installed ? "切回 Codex，在右下角悬停查看明细，单击即可固定。\n在新对话中输入 $token-usage 可查看用量看板。" :
                code == 2 ? "已保留原有文件。升级前请先退出挂件，备份并移走旧目录，\n然后重新运行安装器。" :
                "请在安装目录中打开 widget 文件夹，\n手动运行 CodexUsageWidget.exe。",
                112,58,10,false,ForeColor);
            var path = AddText(directory,176,28,9,false,Color.FromArgb(101,94,88));
            path.AutoEllipsis = true;
            startup = new CheckBox { Text = "随 Windows 登录启动", AutoSize = true, Location = new Point(32,219), Visible = installed };
            Controls.Add(startup);
            var open = new Button { Text = "打开目录", FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(32,258,120,40),
                                    ForeColor = clay, Enabled = Directory.Exists(directory) };
            open.FlatAppearance.BorderSize = 0;
            open.Click += delegate {
                try { Launch(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+folder+"\""); }
                catch(Exception ex) { MessageBox.Show(this,ex.Message,"无法打开目录"); }
            };
            Controls.Add(open);
            var finish = new Button { Text = "完成", FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(342,258,116,40),
                                      BackColor = clay, ForeColor = Color.White };
            finish.FlatAppearance.BorderSize = 0;
            finish.Click += delegate {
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
            AcceptButton = finish;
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
