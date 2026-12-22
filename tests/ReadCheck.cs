using System;
class ReadCheck {
 [STAThread] public static int Main(){
 try {
  var p=Ras.Profiles();Console.WriteLine("Profile enumeration OK");
  foreach(var item in p)Ras.Verify(item);
  Console.WriteLine("RAS state query: "+Ras.State(new Profile{Id=Guid.NewGuid(),Name="Dummy",Book=Ras.Book(false)}));
  Console.WriteLine("PPPoE driver available: "+(Ras.Device().Length>0));
 } catch(Exception e){Console.WriteLine("RAS: "+e.GetType().Name+" "+(e is DialError?((DialError)e).Code:e.HResult));return 1;}
 return 0;
 }
}
static class Program {public static void Log(string op,int c){Console.WriteLine(op+" "+c);}}