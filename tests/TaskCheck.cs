using System;
using System.IO;
using System.Security.Principal;
using System.Runtime.InteropServices;

static class Program {
    public const string VERSION="probe";
    public static void Log(string label,int code){Console.WriteLine(label+" "+code);}
}
class ProbeFolder {
    public Exception Error;
    public string Source;
    public object GetTask(string name){
        if(Error!=null)throw Error;
        return new {Definition=new {RegistrationInfo=new {Source=Source}}};
    }
}
class TaskCheck {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr FindResource(IntPtr module,IntPtr name,IntPtr type);
    [DllImport("kernel32.dll")] static extern IntPtr LoadResource(IntPtr module,IntPtr info);
    [DllImport("kernel32.dll")] static extern IntPtr LockResource(IntPtr resource);
    [DllImport("kernel32.dll")] static extern int SizeofResource(IntPtr module,IntPtr info);
    [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
    static void CheckManifest(string path){
        IntPtr module=LoadLibraryEx(path,IntPtr.Zero,2);
        if(module==IntPtr.Zero)throw new Exception("PE read failed");
        try{
            IntPtr info=FindResource(module,(IntPtr)1,(IntPtr)24);
            int n=SizeofResource(module,info);
            if(n<=0)throw new Exception("No manifest");
            var bytes=new byte[n];
            Marshal.Copy(LockResource(LoadResource(module,info)),bytes,0,n);
            var doc=new System.Xml.XmlDocument();
            doc.XmlResolver=null;
            doc.Load(new MemoryStream(bytes));
            var level=doc.SelectSingleNode("//*[local-name()='requestedExecutionLevel']");
            Check(level.Attributes["level"].Value=="requireAdministrator"&&level.Attributes["uiAccess"].Value=="false","embedded_admin_manifest");
            var identity=doc.SelectSingleNode("//*[local-name()='assemblyIdentity']");
            Check(identity.Attributes["version"].Value==System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion,"embedded_version");
        }finally{FreeLibrary(module);}
    }
    static string ResolveSid(string account){
        if(account.StartsWith("S-1-",StringComparison.OrdinalIgnoreCase))return new SecurityIdentifier(account).Value;
        return new NTAccount(account).Translate(typeof(SecurityIdentifier)).Value;
    }
    static int count;
    static void Check(bool ok,string label){
        Program.Log(label,ok?0:1);
        if(!ok)throw new Exception(label);
        count++;
    }
    static void MustRethrow(Exception expected,string label){
        try{Options.FindOwnedTask(new ProbeFolder{Error=expected},"x");}
        catch(Exception e){Check(Object.ReferenceEquals(e,expected),label);return;}
        Check(false,label);
    }
    [STAThread] static int Main(string[] args){
        try{
            Check(Options.FindOwnedTask(new ProbeFolder{Error=new FileNotFoundException()},"x")==null,"missing_managed");
            Check(Options.FindOwnedTask(new ProbeFolder{Error=new COMException("missing",unchecked((int)0x80070002))},"x")==null,"missing_com");
            MustRethrow(new UnauthorizedAccessException(),"denied");
            MustRethrow(new COMException("service",unchecked((int)0x800706BA)),"service_error");
            Check(Options.FindOwnedTask(new ProbeFolder{Source="YangMieh.PPPoEDialer"},"x")!=null,"existing_owned");
            bool refused=false;
            try{Options.FindOwnedTask(new ProbeFolder{Source="Other"},"x");}
            catch(Exception e){refused=e.Message=="排程名稱已使用";}
            Check(refused,"foreign_task");
            CheckManifest(args[0]);
            Check(Options.BackgroundFolder()==Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"YangMieh.PPPoEDialer"),"protected_program_path");
            Console.WriteLine("Desktop account match: "+Options.SameDesktopAccount());
            dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            scheduler.Connect();
            dynamic root=scheduler.GetFolder(@"\");
            const int TASK_VALIDATE_ONLY=1;
            foreach(bool machine in new[]{false,true}){
                string name="YangMieh.PPPoE.Probe."+Guid.NewGuid().ToString("N");
                string sid=machine?"SYSTEM":WindowsIdentity.GetCurrent().User.Value;
                int kind=machine?5:3;
                string mode=machine?"boot":"login";
                Check(Options.FindOwnedTask(root,name)==null,mode+"_first_lookup");
                dynamic def=Options.BuildDefinition(scheduler,machine,sid,kind,args[0]);
                string xml=def.XmlText;
                Check(xml.Contains(machine?"<BootTrigger":"<LogonTrigger")&&xml.Contains("<Arguments>--"+mode+"</Arguments>"),mode+"_definition");
                Check(!machine||(xml.Contains("<EventTrigger")&&xml.Contains("Microsoft-Windows-Kernel-Boot")&&xml.Contains("<LogonTrigger")),mode+"_fast_startup_triggers");
                Check((int)def.Principal.RunLevel==1,mode+"_highest");
                string expected=machine?"S-1-5-18":sid;
                Check((int)def.Principal.LogonType==kind&&ResolveSid((string)def.Principal.UserId)==expected,mode+"_principal");
                if(!machine)Check(ResolveSid((string)def.Triggers[1].UserId)==expected,"login_trigger_account");
                Check((string)def.Actions[1].Path==args[0],mode+"_program");
                root.RegisterTaskDefinition(name,def,TASK_VALIDATE_ONLY,sid,null,kind,null);
                Check(Options.FindOwnedTask(root,name)==null,mode+"_validated_without_creation");
            }
            Console.WriteLine("PASS "+count+" scheduler checks");
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}