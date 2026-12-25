using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

internal static class TestUpdates {
    static void Assert(bool pass){if(!pass)throw new Exception("Update verification failed");}
    static void Reject(string input){
        try{UpdateInfo.Parse(input);}catch(Exception){return;}
        throw new Exception("Invalid update feed accepted");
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