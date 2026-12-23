using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Reflection;
using System.Diagnostics;
using System.Linq;
using System.Security.Principal;

[assembly:AssemblyVersion(Program.VERSION+".0")]
[assembly:AssemblyFileVersion(Program.VERSION+".0")]
[assembly:AssemblyProduct("寬頻自動撥號")]
[assembly:AssemblyTitle("PPPoE Dialer")]
[assembly:AssemblyCompany("YangMieh")]
static class Program {
    public const string VERSION="1.0.6";
    static string logfile;
    public static void Log(string what,int code){
        try{lock(typeof(Program))File.AppendAllText(logfile,"{\"time\":\""+DateTime.Now.ToString("o")+"\",\"version\":\""+VERSION+"\",\"event\":\""+what+"\",\"code\":"+code+"}\r\n",Encoding.UTF8);}catch{}
    }
    internal static void StartLog(string folder){
        Directory.CreateDirectory(folder);
        logfile=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd-HHmmssfff")+"-"+Process.GetCurrentProcess().Id+".jsonl");
        Log("start",0);
    }
    [STAThread] public static int Main(string[] args){
        string mode=args.FirstOrDefault()??"";
        bool system=WindowsIdentity.GetCurrent().IsSystem;
        bool background=mode=="--boot"||mode=="--login";
        if((mode!=""&&!background)||system!=(mode=="--boot"))return 2;
        if(!system&&!Options.Admin){
            if(!background)MessageBox.Show("請以系統管理員身分開啟。","寬頻自動撥號");
            return 5;
        }
        try{
            StartLog(Path.Combine(Environment.GetFolderPath(system?Environment.SpecialFolder.ProgramFiles:Environment.SpecialFolder.LocalApplicationData),"YangMieh.PPPoEDialer","logs"));
            Log(system?"system_start":"admin_start",background?1:0);
            if(system){Worker.Run();return 0;}
            bool login=mode=="--login";
            if(login){
                var o=Options.Read(false);
                var shared=Options.Read(true);
                if(o==null||!o.Enabled||(shared!=null&&shared.Enabled)){
                    Log("login_inactive",0);return 0;
                }
            }
            var app=new Application();
            System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall=false;
            if(!login&&!DesktopInstance.CloseOlder())return 0;
            using(var instance=new DesktopInstance()){
                if(!instance.First){instance.Signal(login);return 0;}
                var f=new Form(new Backend(),login);
                f.AttachTray(login);
                app.SessionEnding+=delegate{f.SessionEnding();};
                instance.Listen(f);
                app.Run(f.Win);
            }
            return 0;
        }catch(Exception ex){
            Log("fatal",ex.HResult);
            if(!system)MessageBox.Show("無法啟動，請確認系統環境。錯誤碼 "+ex.HResult,"寬頻自動撥號");
            return 1;
        }
    }
}
