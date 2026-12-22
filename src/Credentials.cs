using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

// One active PPPoE entry per scope. Never read a secret from another profile.
sealed class DialCredentials {
    public readonly string Account,Password;
    public DialCredentials(string account,string password){
        if(String.IsNullOrWhiteSpace(account)||account.Length>256||String.IsNullOrEmpty(password)||password.Length>256||
           account.Contains("\0")||password.Contains("\0"))throw new InvalidDataException();
        Account=account;Password=password;
    }
}
sealed class CredentialStore {
    readonly string folder,path;
    readonly bool shared;
    static readonly SecurityIdentifier system=new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null);
    static readonly SecurityIdentifier admins=new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null);
    internal CredentialStore(string root,bool machine){
        if(String.IsNullOrEmpty(root)||!Path.IsPathRooted(root))throw new IOException();
        folder=Path.Combine(root,"PPPoEDialer");
        path=Path.Combine(folder,"credentials.dat");
        shared=machine;
    }
    public static CredentialStore For(Profile p){
        return new CredentialStore(Environment.GetFolderPath(p.Shared?Environment.SpecialFolder.CommonApplicationData:
            Environment.SpecialFolder.LocalApplicationData),p.Shared);
    }
    static SecurityIdentifier Owner(bool machine){
        if(machine)return admins;
        using(var identity=WindowsIdentity.GetCurrent())return identity.User;
    }
    internal static DirectorySecurity Permissions(bool machine){
        var acl=new DirectorySecurity();
        acl.SetAccessRuleProtection(true,false);
        var owner=Owner(machine);
        acl.SetOwner(owner);
        foreach(var id in new[]{owner,system})
            acl.AddAccessRule(new FileSystemAccessRule(id,FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        return acl;
    }
    // Machine DPAPI requires a private directory. Reject pre-created or redirected paths.
    internal static void CheckAccess(FileSystemSecurity acl,bool machine){
        var owner=Owner(machine);
        var actual=acl.GetOwner(typeof(SecurityIdentifier));
        if(!actual.Equals(owner)&&!actual.Equals(system))throw new UnauthorizedAccessException();
        bool haveOwner=false,haveSystem=false;
        foreach(FileSystemAccessRule rule in acl.GetAccessRules(true,true,typeof(SecurityIdentifier))){
            if(rule.AccessControlType!=AccessControlType.Allow)throw new UnauthorizedAccessException();
            if(rule.IdentityReference.Equals(owner))haveOwner=true;
            else if(rule.IdentityReference.Equals(system))haveSystem=true;
            else throw new UnauthorizedAccessException();
        }
        if(!haveOwner||!haveSystem)throw new UnauthorizedAccessException();
    }
    bool Ready(bool create){
        if(!Directory.Exists(folder)){
            if(!create)return false;
            Directory.CreateDirectory(folder,Permissions(shared));
        }
        if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)throw new UnauthorizedAccessException();
        var acl=Directory.GetAccessControl(folder);
        CheckAccess(acl,shared);
        if(!acl.AreAccessRulesProtected)throw new UnauthorizedAccessException();
        try{
            if((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)
                throw new UnauthorizedAccessException();
        }catch(FileNotFoundException){return false;}
        CheckAccess(File.GetAccessControl(path),shared);
        return true;
    }
    byte[] Binding(Profile p){
        if(shared!=p.Shared||p.Id==Guid.Empty)throw new InvalidDataException();
        return Encoding.UTF8.GetBytes("YangMieh.PPPoEDialer/1/"+(shared?"shared/":"personal/")+p.Id.ToString("N"));
    }
    DataProtectionScope Scope {get{return shared?DataProtectionScope.LocalMachine:DataProtectionScope.CurrentUser;}}
    internal byte[] Protect(Profile p,DialCredentials value){
        byte[] bytes=Encoding.Unicode.GetBytes(value.Account+"\0"+value.Password);
        try{return ProtectedData.Protect(bytes,Binding(p),Scope);}
        finally{Array.Clear(bytes,0,bytes.Length);}
    }
    internal DialCredentials Unprotect(Profile p,byte[] data){
        byte[] bytes=ProtectedData.Unprotect(data,Binding(p),Scope);
        try{
            int i=0;
            while(i+1<bytes.Length&&(bytes[i]!=0||bytes[i+1]!=0))i+=2;
            if(i+2>=bytes.Length||(bytes.Length%2)!=0)throw new InvalidDataException();
            return new DialCredentials(Encoding.Unicode.GetString(bytes,0,i),
                Encoding.Unicode.GetString(bytes,i+2,bytes.Length-i-2));
        }finally{Array.Clear(bytes,0,bytes.Length);}
    }
    public DialCredentials Load(Profile p){
        if(!Ready(false))return null;
        var size=new FileInfo(path).Length;
        if(size==0)return null;
        if(size>16384)throw new InvalidDataException();
        return Unprotect(p,File.ReadAllBytes(path));
    }
    public DialCredentials Required(Profile p){
        try{
            var data=Load(p);
            if(data!=null)return data;
        }catch(Exception e){Program.Log("credentials_read_error",e.HResult);}
        throw new Exception("無法載入帳密，請重新輸入並套用。");
    }
    public void Save(Profile p,DialCredentials data){
        var encrypted=Protect(p,data);
        bool exists=Ready(true);
        var temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
        var access=new FileSecurity();
        access.SetOwner(Owner(shared));
        access.SetAccessRuleProtection(true,false);
        foreach(var id in new[]{Owner(shared),system})
            access.AddAccessRule(new FileSystemAccessRule(id,FileSystemRights.FullControl,AccessControlType.Allow));
        using(var stream=new FileStream(temp,FileMode.CreateNew,FileSystemRights.FullControl,
            FileShare.None,4096,FileOptions.WriteThrough,access)){
            stream.Write(encrypted,0,encrypted.Length);
        }
        CheckAccess(File.GetAccessControl(temp),shared);
        if(exists)File.Replace(temp,path,null);else File.Move(temp,path);
        var verified=Required(p);
        if(verified.Account!=data.Account||verified.Password!=data.Password)throw new IOException();
        Program.Log("credentials_saved",shared?1:0);
    }
    public void Forget(){
        if(Ready(false)){
            using(var stream=new FileStream(path,FileMode.Truncate,FileAccess.Write,FileShare.None))stream.Flush(true);
        }
        Program.Log("credentials_cleared",shared?1:0);
    }
}
