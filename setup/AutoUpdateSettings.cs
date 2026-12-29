using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// Shared by the installer and the widget. No marker means manual upgrades.
// The old installation keeps the attempted version if setup has to roll back.
internal static class AutoUpdateSettings {
    const string FileName="auto-update.enabled";
    static string Read(string folder) {
        var file=new FileInfo(Path.Combine(folder,FileName));
        if(!file.Exists || (file.Attributes & FileAttributes.ReparsePoint)!=0 || file.Length>32)return null;
        string value=File.ReadAllText(file.FullName,Encoding.ASCII);
        return Regex.IsMatch(value,@"\Aon(:[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})?\z")?value:null;
    }
    internal static bool Enabled(string folder) {return Read(folder)!=null;}
    internal static void SetEnabled(string folder,bool enabled) {
        string path=Path.Combine(folder,FileName);
        if(Enabled(folder)){
            if(!enabled)File.Delete(path);
        }else if(enabled){
            using(var s=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                byte[] data=Encoding.ASCII.GetBytes("on");
                s.Write(data,0,data.Length);
            }
        }
    }
    internal static bool CanAttempt(string folder,string version) {
        string value=Read(folder);
        return value!=null && value!="on:"+version;
    }
    internal static bool MarkAttempt(string folder,string version) {
        if(!CanAttempt(folder,version))return false;
        string path=Path.Combine(folder,FileName);
        string temp=path+"."+Guid.NewGuid().ToString("N");
        try {
            File.WriteAllText(temp,"on:"+version,Encoding.ASCII);
            // Replace only an existing marker. Cancelling during a download must win.
            File.Replace(temp,path,null);
            return true;
        }finally{
            if(File.Exists(temp))File.Delete(temp);
        }
    }
    internal static bool Pending(string folder,string version) {return Read(folder)=="on:"+version;}
}
