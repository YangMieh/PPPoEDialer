using System;
using System.IO;
using System.Threading;
using System.Linq;
using System.Diagnostics;
using System.Security.Principal;
using System.Security.AccessControl;
using System.Runtime.InteropServices;
using Microsoft.Win32;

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
    // 2: the user disconnected. Versions up to 1.0.5 wrote 1, mostly by themselves after one failed startup, so 1 is not a request to stay offline.
    static int PauseValue(bool machine){return Convert.ToInt32(Registry.GetValue((machine?@"HKEY_LOCAL_MACHINE\":@"HKEY_CURRENT_USER\")+Key,"Paused",0));}
    public static bool Paused(bool machine){return PauseValue(machine)==2;}
    public static void Pause(bool machine,bool value){using(var k=Root(machine).CreateSubKey(Key))k.SetValue("Paused",value?2:0);}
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
    internal static RegistryKey Store(bool machine,bool write){return write?Root(machine).CreateSubKey(Key):Root(machine).OpenSubKey(Key);}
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
        if(String.Equals(src,dst,StringComparison.OrdinalIgnoreCase))return dst;
        if(!File.Exists(dst)||!File.ReadAllBytes(src).SequenceEqual(File.ReadAllBytes(dst)))File.Copy(src,dst,true);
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
        def.Settings.Priority=5;
        dynamic trigger=def.Triggers.Create(machine?8:9);
        if(!machine)trigger.UserId=sid;
        else{
            // Fast startup resumes session 0 instead of booting it, so a boot trigger alone is not enough.
            // A second start is ignored while the worker is running.
            dynamic resume=def.Triggers.Create(0);
            resume.Subscription=ResumeQuery;
            def.Triggers.Create(9);
        }
        dynamic action=def.Actions.Create(0);action.Path=exe;
        action.Arguments=machine?"--boot":"--login";
        return def;
    }
    internal const string ResumeQuery="<QueryList><Query Id=\"0\" Path=\"System\"><Select Path=\"System\">*[System[Provider[@Name='Microsoft-Windows-Kernel-Boot'] and EventID=27]]</Select></Query></QueryList>";
    static void Disable(Options previous){
        if(previous==null||!previous.Enabled)return;
        dynamic root=Scheduler().GetFolder(@"\");
        dynamic task=FindOwnedTask(root,TaskName(previous.Machine));
        if(task!=null){task.Enabled=false;if(previous.Machine)task.Stop(0);}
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
        dynamic job=Register();
        Disable(other);Write();
        // Personal redial stays in the current window. Only SYSTEM needs a separate worker.
        if(Machine&&Retry)job.Run(null);
        Program.Log("task_registered",Machine?1:0);
    }
    dynamic Register(){
        dynamic scheduler=Scheduler();dynamic root=scheduler.GetFolder(@"\");
        dynamic old=FindOwnedTask(root,TaskName(Machine));
        // The running worker may be an older version. Never stop the login task: it can be this process.
        if(old!=null&&Machine)StopTask(old);
        string exe=Install();
        string sid=Machine?"SYSTEM":WindowsIdentity.GetCurrent().User.Value;
        int kind=Machine?5:3;
        dynamic def=BuildDefinition(scheduler,Machine,sid,kind,exe);
        return root.RegisterTaskDefinition(TaskName(Machine),def,6,sid,null,kind,null);
    }
    static void StopTask(dynamic task){
        task.Stop(0);
        for(int i=0;i<50&&Worker.Alive();i++)Thread.Sleep(100);
    }
    // Opening a newer version moves the existing task to it. Settings and credentials stay as they are.
    public bool Ensure(){
        if(!Enabled)return false;
        dynamic root=Scheduler().GetFolder(@"\");
        dynamic task=FindOwnedTask(root,TaskName(Machine));
        string want=Path.Combine(BackgroundFolder(),"PPPoEDialer-"+Program.VERSION+".exe");
        if(task!=null&&task.Enabled&&File.Exists(want)&&
           String.Equals((string)task.Definition.Actions[1].Path,want,StringComparison.OrdinalIgnoreCase))return false;
        dynamic job=Register();
        int paused=PauseValue(Machine);
        if(paused==1){Pause(Machine,false);Program.Log("old_pause_cleared",0);}
        else if(Machine&&paused==0)job.Run(null);
        Program.Log("task_refreshed",Machine?1:0);
        return true;
    }
}
// Progress and the last automatic result, shared between the worker and the window.
sealed class Live {
    public int Phase,Attempt,Code,LastCode; // Phase 0 idle, 1 dialing, 2 waiting
    public DateTime Next=DateTime.MinValue,LastTime=DateTime.MinValue;
    public static Live Read(bool machine){
        var v=new Live();
        using(var k=Options.Store(machine,false)){
            if(k==null)return v;
            v.Phase=Num(k,"Phase");v.Attempt=Num(k,"Attempt");v.Code=Num(k,"Code");v.LastCode=Num(k,"LastCode");
            v.Next=Time(k,"Next");v.LastTime=Time(k,"LastTime");
        }
        return v;
    }
    static int Num(RegistryKey k,string name){object o=k.GetValue(name);return o is int?(int)o:0;}
    static DateTime Time(RegistryKey k,string name){
        DateTime t;
        return DateTime.TryParse(k.GetValue(name) as string,System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind,out t)?t.ToUniversalTime():DateTime.MinValue;
    }
    public void Save(bool machine){
        using(var k=Options.Store(machine,true)){
            k.SetValue("Phase",Phase);k.SetValue("Attempt",Attempt);k.SetValue("Code",Code);k.SetValue("Next",Next.ToString("o"));
            if(LastTime!=DateTime.MinValue){k.SetValue("LastCode",LastCode);k.SetValue("LastTime",LastTime.ToString("o"));}
        }
    }
    public void Dialing(){Phase=1;Attempt++;}
    public void Waiting(int code,int seconds){Phase=2;Code=code;Next=DateTime.UtcNow.AddSeconds(seconds);Result(code);}
    public void Done(int code){Phase=0;Attempt=0;Code=code;Result(code);}
    public void Idle(){Phase=0;Attempt=0;}
    void Result(int code){LastTime=DateTime.UtcNow;LastCode=code;}
}
sealed class RetryPolicy {
    // Without automatic redial, startup still keeps trying for five minutes.
    public const int StartupSeconds=300;
    static readonly int[] first={5,5,10,10,15,15,30,60},later={5,15,30,60};
    // An unclean restart can leave the previous session open at the provider for a minute or two,
    // which is also reported as 691. Spread the three attempts out.
    static readonly int[] denied={30,90};
    int fails,refused;
    public bool Seen,Blocked;
    public int Delay(int problem){
        if(DialError.Denied(problem)){
            // These credentials already worked in this run.
            if(Seen)return 300;
            if(refused>=denied.Length){Blocked=true;return 0;}
            return denied[refused++];
        }
        var steps=Seen?later:first;
        return steps[Math.Min(fails++,steps.Length-1)];
    }
    public bool GiveUp(bool retry,double seconds){return Blocked||(!retry&&seconds>=StartupSeconds);}
    public void Connected(){Seen=true;fails=refused=0;Blocked=false;}
    public bool Need(bool auto,bool retry,bool paused,int status){
        if(status==1)Connected();
        return status==0&&!Blocked&&!paused&&(Seen?retry:auto);
    }
}
static class Worker {
    const string Signal=@"Global\YangMieh.PPPoEDialer.Worker";
    internal static void DialStored(Profile p){
        Ras.Verify(p);
        DialStored(p,CredentialStore.For(p).Required,Ras.Dial);
    }
    internal static void DialStored(Profile p,Func<Profile,DialCredentials> read,Action<Profile,string,string> dial){
        var data=read(p);
        Program.Log("credentials_loaded",p.Shared?1:0);
        dial(p,data.Account,data.Password);
    }
    // Objects made by SYSTEM are read-only to administrators unless the ACL says otherwise.
    internal static EventWaitHandle NewSignal(string name){
        var acl=new EventWaitHandleSecurity();
        foreach(var kind in new[]{WellKnownSidType.LocalSystemSid,WellKnownSidType.BuiltinAdministratorsSid})
            acl.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(kind,null),EventWaitHandleRights.FullControl,AccessControlType.Allow));
        bool made;return new EventWaitHandle(false,EventResetMode.ManualReset,name,out made,acl);
    }
    // The event exists only while the worker process does.
    public static bool Alive(){
        EventWaitHandle h;
        try{if(!EventWaitHandle.TryOpenExisting(Signal,out h))return false;}
        catch(UnauthorizedAccessException){return true;}
        h.Dispose();return true;
    }
    public static void Stop(){
        EventWaitHandle h;
        if(EventWaitHandle.TryOpenExisting(Signal,out h))using(h)h.Set();
    }
    static int CodeOf(Exception e){var d=e as DialError;return d==null?e.HResult:d.Code;}
    public static void Run(){
        if(!WindowsIdentity.GetCurrent().IsSystem)return;
        using(var stop=NewSignal(Signal)){
            var live=Live.Read(true);live.Idle();
            Loop(new Steps{
                Read=()=>Options.Read(true),Paused=()=>Options.Paused(true),Line=Ras.Line,Dial=DialStored,
                Wait=ms=>stop.WaitOne(ms),Save=v=>v.Save(true)},live);
        }
    }
    // Injected so that the retry rules can be tested without a clock, a scheduler or RAS.
    internal sealed class Steps {
        public Func<Options> Read;public Func<bool> Paused;public Func<int> Line;public Action<Profile> Dial;
        public Func<int,bool> Wait;public Action<Live> Save;public Func<DateTime> Now=()=>DateTime.UtcNow;
    }
    internal static string Loop(Steps x,Live live){
        string why=Watch(x,live);
        live.Idle();
        try{x.Save(live);}catch(Exception e){Program.Log("live_error",e.HResult);}
        Program.Log("worker_exit_"+why,live.LastCode);
        return why;
    }
    static string Watch(Steps x,Live live){
        var policy=new RetryPolicy();string token=null;
        DateTime begin=x.Now(),next=DateTime.MinValue;int lastLogged=0;
        while(true){
            Options o=null;
            try{
                o=x.Read();
                if(o==null||!o.Enabled)return "disabled";
                if(x.Paused())return "paused";
                if(token!=o.Token){policy=new RetryPolicy();token=o.Token;begin=x.Now();next=DateTime.MinValue;}
                int state=x.Line();
                if(state==1){
                    if(live.Phase!=0){live.Idle();x.Save(live);}
                    policy.Connected();next=DateTime.MinValue;
                    if(!o.Retry)return "connected";
                }else if(policy.Need(o.Auto,o.Retry,false,state)&&x.Now()>=next){
                    live.Dialing();x.Save(live);
                    if(live.Attempt<=5||live.Attempt%30==0)Program.Log("worker_dial",live.Attempt);
                    x.Dial(o.Item);
                    policy.Connected();live.Done(0);x.Save(live);lastLogged=0;
                    Program.Log("connected",0);
                    if(!o.Retry)return "connected";
                }
            }catch(Exception e){
                int code=CodeOf(e);
                if(x.Wait(0))return "stopped";
                if(code==600){live.Attempt--;next=x.Now().AddSeconds(3);}
                else{
                    int delay=policy.Delay(code);
                    if(code!=lastLogged||live.Attempt<=5||live.Attempt%30==0){Program.Log("dial_error",code);lastLogged=code;}
                    if(policy.GiveUp(o!=null&&o.Retry,(x.Now()-begin).TotalSeconds)){live.Done(code);return "gave_up";}
                    next=x.Now().AddSeconds(delay);live.Waiting(code,delay);
                    try{x.Save(live);}catch(Exception ex){Program.Log("live_error",ex.HResult);}
                }
            }
            if(x.Wait(1000))return "stopped";
        }
    }
}
