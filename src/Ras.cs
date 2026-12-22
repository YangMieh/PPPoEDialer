using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.IO;
using System.Linq;

sealed class Profile {
    public string Name, Book;
    public Guid Id;
    public bool Shared;
    public override string ToString(){ return Name+(Shared?"  ·  共用":"  ·  個人"); }
}
sealed class DialError : Exception {
    public int Code;
    public DialError(int c,string op) : base(op+"  ·  "+c+"  "+Explain(c)){Code=c;}
    static string Explain(int c){
      switch(c){
        case 5:return "請確認系統管理員權限";
        case 623:return "找不到指定的寬頻連線";
        case 651:return "請檢查數據機與網路線";
        case 678:case 815:return "寬頻設備沒有回應";
        case 691:return "認證失敗，請檢查寬頻帳號與密碼";
        case 711:return "請檢查 Windows 遠端存取服務";
        case 813:return "已有寬頻連線，請先確認目前狀態";
        case 183:return "連線名稱已存在，請改名或選用現有連線";
        default:var msg=new StringBuilder(512);return Ras.RasGetErrorStringW(c,msg,512)==0?msg.ToString().Trim():"Windows 無法完成操作";
      }
    }
}
static class Ras {
    // Win64 Windows SDK 10.0.26100, ras.h (4-byte packing). See tests/layout.cpp.
    const string Dll="rasapi32.dll";
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] internal static extern int RasGetErrorStringW(int code,StringBuilder msg,int length);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int RasEnumEntriesW(string reserved,string book,[In,Out] byte[] entries,ref int size,out int count);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int RasGetEntryPropertiesW(string book,string name,[In,Out] byte[] data,ref int size,IntPtr dev,IntPtr n);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int RasSetEntryPropertiesW(string book,string name,byte[] data,int size,IntPtr dev,int n);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int RasValidateEntryNameW(string book,string name);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int RasEnumDevicesW([In,Out] byte[] data,ref int size,out int count);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int RasSetCredentialsW(string book,string name,byte[] data,bool clear);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int RasGetCredentialsW(string book,string name,[In,Out] byte[] data);
    [DllImport(Dll,ExactSpelling=true)] static extern int RasEnumConnectionsW([In,Out] byte[] data,ref int size,out int count);
    [DllImport(Dll,ExactSpelling=true)] static extern int RasGetConnectStatusW(IntPtr handle,[In,Out] byte[] status);
    [DllImport(Dll,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int RasDialW(byte[] ext,string book,byte[] args,int type,IntPtr notify,out IntPtr handle);
    [DllImport(Dll,ExactSpelling=true)] static extern int RasHangUpW(IntPtr handle);
    static void Check(int e,string op){if(e!=0)throw new DialError(e,op);}
    static void Put(byte[] b,int p,int v){Buffer.BlockCopy(BitConverter.GetBytes(v),0,b,p,4);}
    static int Num(byte[] b,int p){return BitConverter.ToInt32(b,p);}
    static void Set(byte[] b,int p,string v,int max){
        if(v==null||v.Length>max||v.Contains("\0"))throw new Exception("欄位長度或格式不正確");
        Encoding.Unicode.GetBytes(v,0,v.Length,b,p);
    }
    static string Str(byte[] b,int p,int max){
        int n=0;while(n<max*2 && (b[p+n]!=0||b[p+n+1]!=0))n+=2;
        return Encoding.Unicode.GetString(b,p,n);
    }
    static Guid GuidAt(byte[] b,int p){var g=new byte[16];Buffer.BlockCopy(b,p,g,0,16);return new Guid(g);}
    static byte[] Buf(int item,int total=0){var b=new byte[Math.Max(item,total)];Put(b,0,item);return b;}
    delegate int ListCall(byte[] b,ref int len,out int count);
    static byte[] ListData(int size,ListCall call,out int count){
        int n=size;count=0;
        for(int i=0;i<4;i++){
            var b=Buf(size,n);
            int e=call(b,ref n,out count);
            if(e==603 && n>0 && n<=16777216)continue;
            Check(e,"讀取連線清單");
            if(count<0||count>b.Length/size)throw new Exception("連線清單格式不符");
            return b;
        }
        throw new Exception("連線清單正在變更，請重試");
    }
    public static string Folder(bool all){return Path.Combine(Environment.GetFolderPath(all?Environment.SpecialFolder.CommonApplicationData:Environment.SpecialFolder.ApplicationData),@"Microsoft\Network\Connections\Pbk");}
    public static string Book(bool all){return Path.Combine(Folder(all),"rasphone.pbk");}
    static byte[] Entry(string book,string name){
        int n=6724;var data=Buf(n);
        int e=RasGetEntryPropertiesW(book,name,data,ref n,IntPtr.Zero,IntPtr.Zero);
        if(e==603&&n>6724&&n<16777216){data=Buf(6724,n);e=RasGetEntryPropertiesW(book,name,data,ref n,IntPtr.Zero,IntPtr.Zero);}
        Check(e,"讀取寬頻設定");return data;
    }
    static bool IsBroadband(byte[] b){return Num(b,3496)==5&&String.Equals(Str(b,1892,16),"PPPoE",StringComparison.OrdinalIgnoreCase);}
    public static List<Profile> Profiles(){
        int count;
        var b=ListData(1048,delegate(byte[] a,ref int n,out int c){return RasEnumEntriesW(null,null,a,ref n,out c);},out count);
        var items=new List<Profile>();
        for(int i=0;i<count;i++){
            int p=i*1048;
            var item=new Profile{Name=Str(b,p+4,256),Shared=(Num(b,p+520)&1)!=0,Book=Str(b,p+524,260)};
            if(String.IsNullOrEmpty(item.Book))item.Book=Book(item.Shared);
            try{var entry=Entry(item.Book,item.Name);if(!IsBroadband(entry))continue;
                item.Id=GuidAt(entry,3508);items.Add(item);
            }catch(DialError e){Program.Log("entry_skip",e.Code);}
        }
        return items;
    }
    public static void Verify(Profile q){
        var data=Entry(q.Book,q.Name);
        if(!IsBroadband(data)||q.Id==Guid.Empty||GuidAt(data,3508)!=q.Id)throw new Exception("連線項目已變更，請重新選取");
    }
    public static string Device(){
        int count;var b=ListData(296,RasEnumDevicesW,out count);
        for(int i=0;i<count;i++)if(String.Equals(Str(b,296*i+4,16),"PPPoE",StringComparison.OrdinalIgnoreCase))return Str(b,296*i+38,128);
        throw new Exception("找不到 Windows PPPoE 裝置，請檢查 WAN Miniport");
    }
    public static byte[] Settings(string device){
        var data=Buf(6724);
        Put(data,4,0x10);Put(data,324,12);Put(data,328,1);Put(data,3496,5);
        Set(data,1892,"PPPoE",16);Set(data,1926,device,128);Put(data,4048,0x2000);
        return data;
    }
    public static Profile Create(string name,bool all){
        string book=Book(all);var data=Settings(Device());
        Directory.CreateDirectory(Folder(all));
        Check(RasValidateEntryNameW(book,name),"檢查名稱");
        Check(RasSetEntryPropertiesW(book,name,data,data.Length,IntPtr.Zero,0),"建立連線");
        var q=new Profile{Book=book,Name=name,Shared=all,Id=GuidAt(Entry(book,name),3508)};
        Verify(q);Program.Log("profile_created",0);return q;
    }
    static byte[] Cred(Profile p){
        var b=Buf(1068);Put(b,4,p.Shared?11:3);return b;
    }
    static byte[] Load(Profile p){
        var b=Cred(p);int e=RasGetCredentialsW(p.Book,p.Name,b);
        if(e!=0 || (Num(b,4)&3)!=3){Array.Clear(b,0,b.Length);Check(e,"讀取已儲存的帳密");throw new Exception("請輸入寬頻帳號與密碼");}
        return b;
    }
    public static string SavedUser(Profile p){
        var b=Load(p);try{return Str(b,8,256);}finally{Array.Clear(b,0,b.Length);}
    }
    public static void Save(Profile p,string user,string pass,bool forget){
        Verify(p);var b=Cred(p);
        try{
            if(!forget){Set(b,8,user,256);Set(b,522,pass,256);}
            Check(RasSetCredentialsW(p.Book,p.Name,b,forget),forget?"清除已儲存的帳密":"儲存帳密");
            if(!forget&&SavedUser(p).Length==0)throw new Exception("Windows 未儲存認證，請檢查系統原則");
        }finally{Array.Clear(b,0,b.Length);}
    }
    // 0 disconnected, 1 connected, 2 transitioning
    public static int State(Profile p){
        int count;var data=ListData(1388,RasEnumConnectionsW,out count);
        for(int i=0;i<count;i++){
            int k=i*1388;Guid id=GuidAt(data,k+1344);
            if(id==Guid.Empty ? !(String.Equals(Str(data,k+12,256),p.Name,StringComparison.OrdinalIgnoreCase)&&String.Equals(Str(data,k+818,260),p.Book,StringComparison.OrdinalIgnoreCase)) : id!=p.Id)continue;
            var status=Buf(608);Check(RasGetConnectStatusW(new IntPtr(BitConverter.ToInt64(data,k+4)),status),"讀取撥號狀態");
            return Num(status,4)==0x2000?1:2;
        }
        return 0;
    }
    public static byte[] Params(Profile p,string user,string pass){
        var b=Buf(2120);Set(b,4,p.Name,256);
        if(pass==null){
            var c=Load(p);
            try{Buffer.BlockCopy(c,8,b,1034,1028);}finally{Array.Clear(c,0,c.Length);}
        }else{Set(b,1034,user,256);Set(b,1548,pass,256);}
        return b;
    }
    public static void Dial(Profile p,string user,string pass){
        using(var gate=new System.Threading.Mutex(false,@"Global\YangMieh.PPPoEDialer."+p.Id.ToString("N"))){
            bool held=false;
            try{
                try{held=gate.WaitOne(0);}catch(System.Threading.AbandonedMutexException){held=true;}
                if(!held)throw new DialError(600,"正在撥號");
                Verify(p);
                if(State(p)!=0)throw new DialError(600,"連線狀態已變更");
                DialNow(p,user,pass);
            }finally{if(held)gate.ReleaseMutex();}
        }
    }
    static void DialNow(Profile p,string user,string pass){
        var b=Params(p,user,pass);var ext=Buf(60);Put(ext,4,0x1C0);
        try{
            IntPtr h;int e=RasDialW(ext,p.Book,b,0,IntPtr.Zero,out h);
            if(e!=0&&h!=IntPtr.Zero)RasHangUpW(h);
            Check(e,"撥號失敗");
        }finally{Array.Clear(b,0,b.Length);}
    }
}
