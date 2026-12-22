using System;
using System.IO;
using System.Threading;
using System.Linq;
using System.Diagnostics;
using System.Security.Principal;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Net.NetworkInformation;

sealed class Options {
    public Profile Item;
    public bool Auto,Retry,Remember;
    public bool Machine {get{return Item.Shared;}}
    public bool Enabled {get{return Remember&&(Auto||Retry);}}
    public string Token=Guid.NewGuid().ToString("N");
    const string Key=@"Software\YangMieh\PPPoEDialer";
    public static bool Admin {get{return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);}}
    static RegistryKey Root(bool machine){return machine?Registry.LocalMachine:Registry.CurrentUser;}
    public static Options Read(bool machine){
        using(var k=Root(machine).OpenSubKey(Key)){
            if(k==null)return null;
            Guid id;string name=k.GetValue("Entry") as string;string token=k.GetValue("Token") as string;
            if(String.IsNullOrEmpty(name)||String.IsNullOrEmpty(token)||!Guid.TryParse(k.GetValue("Id") as string,out id)||id==Guid.Empty)return null;
            return new Options{Item=new Profile{Id=id,Name=name,Shared=machine,Book=machine?Ras.Book(true):k.GetValue("Phonebook") as string},
                Remember=(int)k.GetValue("Remember",0)==1,Auto=(int)k.GetValue("Auto",0)==1,Retry=(int)k.GetValue("Retry",0)==1,Token=token};
        }
    }
    public static bool Flag(bool machine,string flag){return Convert.ToInt32(Registry.GetValue((machine?@"HKEY_LOCAL_MACHINE\":@"HKEY_CURRENT_USER\")+Key,flag,0))==1;}
    public static void Flag(bool machine,string flag,bool value){
        using(var k=Root(machine).CreateSubKey(Key)){k.SetValue(flag,value?1:0);}
    }
    public static void Pause(bool machine,bool value){Flag(machine,"Paused",value);}
    void Write(){
        using(var k=Root(Machine).CreateSubKey(Key)){
            k.SetValue("Token","");
            k.SetValue("Entry",Item.Name);k.SetValue("Id",Item.Id.ToString());
            k.SetValue("Phonebook",Item.Book);
            k.SetValue("Auto",Auto?1:0);k.SetValue("Retry",Retry?1:0);
            k.SetValue("Remember",Remember?1:0);k.SetValue("Paused",0);
            k.SetValue("Token",Token);
        }
    }
    static string TaskName(bool all){
        return "YangMieh.PPPoE."+(all?"Boot":WindowsIdentity.GetCurrent().User.Value);
    }
    static dynamic Scheduler(){dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));service.Connect();return service;}
    // A UAC prompt can be approved using an account other than the desktop user.
    [DllImport("wtsapi32.dll",CharSet=CharSet.Unicode)]
    static extern bool WTSQuerySessionInformation(IntPtr server,int session,int field,out IntPtr buffer,out int size);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr buffer);
    static string SessionField(int field){
        IntPtr ptr;int size;
        if(!WTSQuerySessionInformation(IntPtr.Zero,-1,field,out ptr,out size))return "";
        try{return Marshal.PtrToStringUni(ptr)??"";}finally{WTSFreeMemory(ptr);}
    }
    internal static bool SameDesktopAccount(){
        string user=SessionField(5),domain=SessionField(7);
        if(user.Length==0)return false;
        using(var identity=WindowsIdentity.GetCurrent()){
            var account=new NTAccount(domain,user);
            if(String.Equals(account.Value,identity.Name,StringComparison.OrdinalIgnoreCase))return true;
            try{return identity.User.Equals(account.Translate(typeof(SecurityIdentifier)));}
            catch(IdentityNotMappedException){return false;}
        }
    }
    internal static string BackgroundFolder(){
        string root=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if(String.IsNullOrEmpty(root))throw new Exception("無法取得 Program Files 路徑");
        return Path.Combine(root,"YangMieh.PPPoEDialer");
    }
    static string Install(){
        string folder=BackgroundFolder();
        Directory.CreateDirectory(folder);
        if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)throw new Exception("拒絕使用重新導向的程式目錄");
        string src=System.Reflection.Assembly.GetExecutingAssembly().Location;
        string dst=Path.Combine(folder,"PPPoEDialer-"+Program.VERSION+".exe");
        if(!File.Exists(dst))File.Copy(src,dst,false);
        if((File.GetAttributes(dst)&FileAttributes.ReparsePoint)!=0||!File.ReadAllBytes(src).SequenceEqual(File.ReadAllBytes(dst)))throw new Exception("背景程式與目前版本不一致，未更新排程");
        return dst;
    }
    internal static object FindOwnedTask(object folder,string name){
        dynamic task;
        try{task=((dynamic)folder).GetTask(name);}
        catch(Exception e){
            // The COM binder can translate ERROR_FILE_NOT_FOUND to FileNotFoundException.
            if(e.HResult!=unchecked((int)0x80070002))throw;
            return null;
        }
        if(task.Definition.RegistrationInfo.Source!="YangMieh.PPPoEDialer")throw new Exception("排程名稱已使用");
        return task;
    }
    internal static dynamic BuildDefinition(dynamic scheduler,bool machine,string sid,int kind,string exe){
        dynamic def=scheduler.NewTask(0);
        def.RegistrationInfo.Source="YangMieh.PPPoEDialer";
        def.RegistrationInfo.Description="寬頻自動撥號及斷線監看";
        def.Settings.DisallowStartIfOnBatteries=false;def.Settings.StopIfGoingOnBatteries=false;
        def.Settings.ExecutionTimeLimit="PT0S";def.Settings.MultipleInstances=2;
        def.Settings.StartWhenAvailable=true;def.Settings.AllowDemandStart=true;
        def.Principal.UserId=sid;def.Principal.LogonType=kind;def.Principal.RunLevel=1; // TASK_RUNLEVEL_HIGHEST (ignored for SYSTEM)
        dynamic trigger=def.Triggers.Create(machine?8:9);
        if(!machine)trigger.UserId=sid;
        dynamic action=def.Actions.Create(0);action.Path=exe;
        action.Arguments=machine?"--boot":"--login";
        return def;
    }
    static void Disable(Options previous){
        if(previous==null||!previous.Enabled)return;
        dynamic root=Scheduler().GetFolder(@"\");
        dynamic task=FindOwnedTask(root,TaskName(previous.Machine));
        if(task!=null)task.Enabled=false;
        previous.Auto=false;previous.Retry=false;previous.Token=Guid.NewGuid().ToString("N");previous.Write();
    }
    public static void Stop(bool machine){Disable(Read(machine));}
    public static void ClearCredentials(Profile p){
        var current=Read(p.Shared);
        if(current!=null&&current.Item.Id==p.Id)CredentialStore.For(p).Forget();
        // Clear any v1.0.4 credentials left in the Windows phone book as well.
        Ras.Save(p,null,null,true);
    }
    public static void Forget(Options o){
        Ras.Verify(o.Item);
        Disable(o);
        ClearCredentials(o.Item);
        o.Remember=false;o.Auto=false;o.Retry=false;o.Write();Program.Log("forget",0);
    }
    public void Apply(){
        var other=Read(!Machine);
        if(!Admin)throw new Exception("請以系統管理員身分套用設定");
        if(Machine&&!String.Equals(Item.Book,Ras.Book(true),StringComparison.OrdinalIgnoreCase))throw new Exception("僅支援 Windows 標準共用電話簿");
        if(!Enabled){Disable(Read(Machine));Disable(other);Write();return;}
        string exe=Install();
        dynamic scheduler=Scheduler();dynamic root=scheduler.GetFolder(@"\");
        FindOwnedTask(root,TaskName(Machine));
        string sid=Machine?"SYSTEM":WindowsIdentity.GetCurrent().User.Value;
        int kind=Machine?5:3;
        dynamic def=BuildDefinition(scheduler,Machine,sid,kind,exe);
        dynamic job=root.RegisterTaskDefinition(TaskName(Machine),def,6,sid,null,kind,null);
        Disable(other);Write();
        // Personal redial stays in the current window. Only SYSTEM needs a separate worker.
        if(Machine&&Retry)job.Run(null);
        Program.Log("task_registered",Machine?1:0);
    }
}
sealed class RetryPolicy {
    static readonly int[] steps={5,15,30,60};
    int fails;
    public bool Seen;
    public bool Blocked;
    public int Delay(int problem){
        if(problem==691||problem==646||problem==647||problem==648||problem==649||problem==709||problem==623||problem==5||problem==1326||problem==1909){Blocked=true;return 0;}
        return steps[Math.Min(fails++,steps.Length-1)];
    }
    public void Connected(){Seen=true;fails=0;Blocked=false;}
    public bool Need(bool auto,bool retry,bool paused,int status){
        if(status==1)Connected();
        return status==0&&!Blocked&&!paused&&(Seen?retry:auto);
    }
}
static class Worker {
    internal static void DialStored(Profile p){
        Ras.Verify(p);
        DialStored(p,CredentialStore.For(p).Required,Ras.Dial);
    }
    internal static void DialStored(Profile p,Func<Profile,DialCredentials> read,Action<Profile,string,string> dial){
        var data=read(p);
        Program.Log("credentials_loaded",p.Shared?1:0);
        dial(p,data.Account,data.Password);
    }
    public static bool Link(){
        return NetworkInterface.GetAllNetworkInterfaces().Any(a=>a.OperationalStatus==OperationalStatus.Up &&
            (a.NetworkInterfaceType==NetworkInterfaceType.Ethernet||a.NetworkInterfaceType==NetworkInterfaceType.Wireless80211||
             a.NetworkInterfaceType==NetworkInterfaceType.GigabitEthernet||a.NetworkInterfaceType==NetworkInterfaceType.FastEthernetT));
    }
    public static void Run(bool machine){
        if(!machine||!WindowsIdentity.GetCurrent().IsSystem)return;
        var policy=new RetryPolicy();string token=null;DateTime next=DateTime.MinValue;
        while(true){
            var o=Options.Read(machine);if(o==null||!o.Enabled)return;
            if(token!=o.Token){policy=new RetryPolicy();token=o.Token;next=DateTime.MinValue;}
            try{
                bool pause=Options.Flag(machine,"Paused");
                int state=Ras.State(o.Item);
                if(state==1){next=DateTime.MinValue;if(!o.Retry)return;}
                if(policy.Need(o.Auto,o.Retry,pause,state)&&DateTime.UtcNow>=next&&Link()){
                    Program.Log("worker_dial",0);
                    DialStored(o.Item);policy.Connected();
                    Program.Log("connected",0);if(!o.Retry)return;
                }
            }catch(DialError e){
                if(e.Code==600){Thread.Sleep(3000);continue;}
                int delay=policy.Delay(e.Code);Program.Log("dial_error",e.Code);
                if(policy.Blocked||!o.Retry){Options.Pause(machine,true);return;}
                next=DateTime.UtcNow.AddSeconds(delay);Program.Log("retry_seconds",delay);
            }catch(Exception){Program.Log("settings_unavailable",1);Options.Pause(machine,true);return;}
            Thread.Sleep(3000);
        }
    }
}