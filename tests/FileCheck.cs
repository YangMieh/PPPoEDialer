using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
class FileCheck {
    [DllImport("rasapi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int RasSetEntryPropertiesW(string book,string name,byte[] data,int size,IntPtr dev,int n);
    [DllImport("rasapi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int RasValidateEntryNameW(string book,string name);
    public static int Main(){
      string name="OfflineSample";
      string file=Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),"Offline-"+Guid.NewGuid().ToString("N")+".pbk");
      var data=Ras.Settings(Ras.Device());
      if(File.Exists(file))return 2;
      int err=RasValidateEntryNameW(file,name);
      Console.WriteLine("Name validation on new file: "+err);
      if(err!=0){
        if(!File.Exists(file))using(File.Open(file,FileMode.CreateNew)){}
        err=RasValidateEntryNameW(file,name);Console.WriteLine("Empty file validation: "+err);
      }
      if(err!=0)return 3;
      err=RasSetEntryPropertiesW(file,name,data,data.Length,IntPtr.Zero,0);
      Console.WriteLine("Offline file creation: "+err);
      if(err!=0 || !File.Exists(file))return 4;
      var line=File.ReadAllLines(file);
      Console.WriteLine("PPPoE file verified: "+Array.Exists(line,x=>x=="Type=5")+" / duplicate check: "+RasValidateEntryNameW(file,name));
      Console.WriteLine("GUID field present: "+Array.Exists(line,x=>x.StartsWith("Guid=",StringComparison.OrdinalIgnoreCase)&&x.Length>20));
      return 0;
    }
}
static class Program {public static void Log(string op,int c){Console.WriteLine(op+" "+c);}}