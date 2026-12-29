using System;
using System.IO;
using System.Net;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;

internal static class TestUpdates {
    static void Assert(bool pass){if(!pass)throw new Exception("Update verification failed");}
    static void Reject(string input){
        try{UpdateInfo.Parse(input);}catch(Exception){return;}
        throw new Exception("Invalid update feed accepted");
    }
    static void CheckSources(string current){
        string stale=current.Replace("1.10.0","1.9.0");
        foreach(bool newerOnRaw in new[]{false,true}){
            string first=newerOnRaw?UpdateAgent.Mirror:UpdateAgent.Primary;
            string second=newerOnRaw?UpdateAgent.Primary:UpdateAgent.Mirror;
            var best=UpdateAgent.Check(host=>host==first?current:stale,2000);
            Assert(best.version=="1.10.0"&&best.FromMirror==newerOnRaw);
            int calls=0;
            UpdateAgent.Download(best,delegate(string url){
                Assert(url==(calls==0?first:second)+best.FileName);
                if(++calls==1)throw new WebException();
            });
            Assert(calls==2);
            calls=0;
            UpdateAgent.Download(best,delegate(string url){
                if(++calls<=2){
                    Assert(url==(calls==1?first:second)+best.FileName);
                    throw new WebException("Service unavailable");
                }
                Assert(url=="https://api.github.com/repos/linyaopeng16-beep/codex-usage-widget/contents/docs/Codex-Meter-v1.10.0-win-x64.exe?ref=main");
            });
            Assert(calls==3);
        }
        var tie=UpdateAgent.Check(host=>current,2000);
        Assert(!tie.FromMirror && tie.Confirmed);
        int downloads=0;
        UpdateAgent.Download(tie,url=>{Assert(url==UpdateAgent.Primary+tie.FileName);downloads++;});
        Assert(downloads==1);
        downloads=0;
        try{
            UpdateAgent.Download(tie,url=>{downloads++;throw new InvalidDataException();});
            throw new Exception("Invalid data accepted");
        }catch(InvalidDataException){Assert(downloads==1);}
        downloads=0;
        try{
            UpdateAgent.Download(tie,url=>{downloads++;throw new WebException();});
            throw new Exception("All download sources unavailable");
        }catch(WebException){Assert(downloads==3);}
        Assert(UpdateAgent.Check(host=>host==UpdateAgent.Primary?"{":current,2000).FromMirror);
        Assert(!UpdateAgent.Check(host=>{
            if(host==UpdateAgent.Mirror)throw new WebException();
            return current;
        },2000).FromMirror);
        try{UpdateAgent.Check(host=>"{}",2000);throw new Exception("Both invalid feeds accepted");}
        catch(IOException){}
        using(var release=new ManualResetEvent(false)){
            try{
                var valid=UpdateAgent.Check(host=>{
                    if(host==UpdateAgent.Primary)release.WaitOne(3000);
                    return current;
                },500);
                Assert(valid.FromMirror);
            }finally{release.Set();}
        }
        Console.WriteLine("Dual feeds: newer version, tie, invalid/unavailable hosts, timeout and three download paths OK");
    }
    static void CheckAutomatic(string current){
        string folder=Path.Combine(Path.GetTempPath(),"meter-options-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try{
            var agent=new UpdateAgent();
            var agreed=UpdateAgent.Check(host=>current,2000);
            int installs=0;
            bool automatic=false;
            Action<UpdateInfo,bool> start=(info,auto)=>{installs++;automatic=auto;};
            agent.ApplyCheck(agreed,"1.9.0",folder,false,start);
            Assert(installs==0 && agent.Current.Label=="一键升级");
            AutoUpdateSettings.SetEnabled(folder,true);
            agent.ApplyCheck(agreed,"1.9.0",folder,true,start);
            agent.ApplyCheck(agreed,"1.10.0",folder,false,start);
            agent.ApplyCheck(agreed,"1.11.0",folder,false,start);
            foreach(var other in new[]{"{}",current.Replace("1.10.0","1.9.1"),
                current.Replace("4096","4097"),current.Replace(agreed.sha256,new string('a',64))}){
                var partial=UpdateAgent.Check(host=>host==UpdateAgent.Mirror?current:other,2000);
                Assert(!partial.Confirmed);
                agent.ApplyCheck(partial,"1.9.0",folder,false,start);
                Assert(installs==0 && agent.Current.Version=="1.10.0" && !agent.Current.Busy);
            }
            agent.ApplyCheck(agreed,"1.9.0",folder,false,(info,auto)=>{throw new IOException();});
            Assert(!agent.Current.Busy && agent.Current.Label=="升级失败 · 重试");
            agent.ApplyCheck(agreed,"1.9.0",folder,false,start);
            Assert(installs==1 && automatic);
            AutoUpdateSettings.SetEnabled(folder,false);
            Assert(!AutoUpdateSettings.MarkAttempt(folder,agreed.version));
            AutoUpdateSettings.SetEnabled(folder,true);
            Assert(AutoUpdateSettings.MarkAttempt(folder,agreed.version));
            Assert(AutoUpdateSettings.Pending(folder,agreed.version));
            var restarted=new UpdateAgent();
            restarted.ApplyCheck(agreed,"1.9.0",folder,false,start);
            Assert(installs==1 && restarted.Current.Label=="一键升级");
            Assert(AutoUpdateSettings.CanAttempt(folder,"1.10.1"));
            restarted.Stop();
            restarted.ApplyCheck(UpdateAgent.Check(host=>current.Replace("1.10.0","1.10.1"),2000),
                                 "1.9.0",folder,false,start);
            Assert(installs==1);
        }finally{
            AutoUpdateSettings.SetEnabled(folder,false);
            Directory.Delete(folder,false);
        }
        Console.WriteLine("Automatic update opt-in, two-feed agreement, manual mode, cancellation and rollback guard OK");
    }
    static int Main(string[] args){
        try{
            if(args.Length==1&&args[0]=="--online"){
                var release=UpdateAgent.Check();
                Console.WriteLine("GitHub update feed v"+release.version+" bytes="+release.bytes);
                return 0;
            }
            var payload=new byte[4096];
            string hash;
            using(var h=SHA256.Create())hash=BitConverter.ToString(h.ComputeHash(payload)).Replace("-","").ToLowerInvariant();
            var data=new JavaScriptSerializer().Serialize(new {version="1.10.0",sha256=hash,bytes=payload.Length});
            CheckSources(data);
            CheckAutomatic(data);
            var info=UpdateInfo.Parse(data);
            Assert(info.NewerThan("1.2.1")&&!info.NewerThan("1.10.0")&&!info.NewerThan("2.0.0"));
            Assert(info.FileName=="Codex-Meter-v1.10.0-win-x64.exe");
            Assert(info.Matches(new MemoryStream(payload)));
            payload[3]=1;
            Assert(!info.Matches(new MemoryStream(payload)));
            Assert(!info.Matches(new MemoryStream(new byte[4095])));
            foreach(string invalid in new[]{"1.10","1.10.0.0","1.01.0","1.2.3/evil","../../../bad","1.0.0?query","1.0.0-beta","9999999.0.0"})
                Reject(data.Replace("1.10.0",invalid));
            Reject("");Reject("null");Reject("{}");Reject(new string('x',4097));
            Reject(data.Replace(hash,"broken"));Reject(data.Replace("4096","-1"));Reject(data.Replace("4096","90000000"));
            Console.WriteLine("Version order, invalid feeds, exact length and SHA256 mismatch checks OK");
            return 0;
        }catch(Exception e){Console.WriteLine(e.GetType().Name+" "+e.Message);return 1;}
    }
}
