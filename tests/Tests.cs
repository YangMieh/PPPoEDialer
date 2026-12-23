using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// A computer with phone books, one PPPoE line, settings and a scheduler. Nothing touches Windows.
class FakeBackend : Backend {
    public List<Profile> Book=new List<Profile>();
    public Dictionary<Guid,string> Accounts=new Dictionary<Guid,string>();
    public Dictionary<bool,Options> Saves=new Dictionary<bool,Options>();
    public Dictionary<bool,KeyValuePair<Guid,DialCredentials>> Vault=new Dictionary<bool,KeyValuePair<Guid,DialCredentials>>();
    public HashSet<bool> PausedSet=new HashSet<bool>();
    public Dictionary<bool,Live> Lives=new Dictionary<bool,Live>{{false,new Live()},{true,new Live()}};
    public Profile Up;public bool Worker,Pending,Same=true;public int Dials,Applies,Stored,Hangs,Ensures;
    public Func<string,string,int> Isp=(u,p)=>p=="good"?0:691;
    public System.Threading.ManualResetEvent Gate;
    public override List<Profile> Profiles(){return Book.ToList();}
    public override string Account(Profile p){string s;return Accounts.TryGetValue(p.Id,out s)?s:"";}
    public override int Line(){return Up!=null?1:Pending?2:0;}
    public override Profile Online(){return Up;}
    public Profile Add(string name,bool shared,string account=""){
        var p=new Profile{Name=name,Shared=shared,Id=Guid.NewGuid(),Book="x"};Book.Add(p);
        if(account.Length>0)Accounts[p.Id]=account;return p;
    }
    public override Profile Create(string name,bool shared){
        if(Book.Any(b=>b.Name==name))throw new DialError(183,"x");
        return Add(name,shared);
    }
    public override void Dial(Profile p,string u,string s){
        Dials++;int e=Isp(u,s);
        if(Gate!=null){Pending=true;Gate.WaitOne();Pending=false;if(cut){cut=false;throw new DialError(631,"x");}}
        if(e!=0)throw new DialError(e,"x");
        Up=p;
    }
    public bool cut;
    public override void DialStored(Profile p){var c=Saved(p);Dial(p,c.Account,c.Password);}
    public override void HangUp(bool pendingOnly){Hangs++;if(Gate!=null&&Pending){cut=true;Gate.Set();}if(!pendingOnly)Up=null;}
    public override DialCredentials Saved(Profile p){
        KeyValuePair<Guid,DialCredentials> v;
        if(Vault.TryGetValue(p.Shared,out v)&&v.Key==p.Id)return v.Value;throw new Exception("無法載入帳密");
    }
    public override void Store(Profile p,DialCredentials d){Stored++;Vault[p.Shared]=new KeyValuePair<Guid,DialCredentials>(p.Id,d);}
    public override void ClearCredentials(Profile p){Vault.Remove(p.Shared);}
    public override Options Read(bool m){Options o;return Saves.TryGetValue(m,out o)?o:null;}
    public override bool Paused(bool m){return PausedSet.Contains(m);}
    public override void Pause(bool m){PausedSet.Add(m);}
    public override void Apply(Options o){
        Applies++;Saves.Remove(!o.Machine);Saves[o.Machine]=o;PausedSet.Remove(o.Machine);Worker=o.Machine&&o.Retry;
    }
    public override bool Ensure(Options o){Ensures++;return false;}
    public override void Forget(Options o){Vault.Remove(o.Machine);Saves[o.Machine]=new Options{Item=o.Item};Worker=false;}
    public override bool WorkerAlive(){return Worker;}
    public override void StopWorker(){Worker=false;Lives[true].Idle();}
    public override Live Progress(bool m){return Lives[m];}
    public override void Record(Live v){Lives[false]=v;}
    public override bool SameUser(){return Same;}
    public Options Configure(Profile p,bool auto=true,bool retry=true,string pass="good"){
        var o=new Options{Item=p,Remember=true,Auto=auto,Retry=retry};
        Saves[p.Shared]=o;Vault[p.Shared]=new KeyValuePair<Guid,DialCredentials>(p.Id,new DialCredentials("user@example",pass));return o;
    }
}
static class Tests {
    static int count;static string folder;
    static void Assert(bool result,string label){Program.Log("check_"+label,result?0:1);if(!result)throw new Exception(label);count++;}
    [STAThread] public static int Main(string[] args){
        folder=Path.GetFullPath(args[0]);
        try{
            Program.StartLog(folder);
            System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall=false;
            RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
            new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            // Clicks raised by the tests must resume on this thread, as they do inside the message loop.
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            PolicyTests();WorkerTests();VaultTests();StateTests();FlowTests();LoginTests();
            File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS "+count+" version "+Program.VERSION);
            return 0;
        }catch(Exception ex){File.WriteAllText(Path.Combine(folder,"error.txt"),"after "+count+"\r\n"+ex);return 1;}
    }
    static void Until(Func<bool> done,string label,int limit=5000){
        var frame=new DispatcherFrame();var sw=System.Diagnostics.Stopwatch.StartNew();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
        timer.Tick+=delegate{if(done()||sw.ElapsedMilliseconds>=limit)frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);timer.Stop();
        Assert(done(),label);
    }
    static void Click(Button b){b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,b));}
    static void Toggle(CheckBox c){c.IsChecked=c.IsChecked!=true;c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,c));}
    static string T(Form f,string name){return f.Get<TextBlock>(name).Text;}
    static string Go(Form f){return f.Get<Button>("Go").Content.ToString();}
    static bool On(Form f,string name){return f.Get<CheckBox>(name).IsChecked==true;}
    static Button Row(FrameworkElement root,string name,int index=0){
        return ((StackPanel)((Border)root).Child).Children.OfType<Button>().Where(b=>b.Name==name).ElementAt(index);
    }
    static CheckBox Boot(FrameworkElement root){return ((StackPanel)((Border)root).Child).Children.OfType<StackPanel>().First().Children.OfType<CheckBox>().First();}
    static List<Form> open=new List<Form>();
    static Form Show(FakeBackend s,bool login=false){
        var f=new Form(s,login);f.Confirm=m=>true;var w=f.Win;
        w.ShowInTaskbar=false;w.ShowActivated=false;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=w.Top=-5000;
        f.AttachTray(login,true);w.Show();Until(()=>f.TestStarted,"shown");open.Add(f);return f;
    }
    static void Close(Form f){f.Quit();Until(()=>f.TestStopped,"closed");}
    // Popups are drawn onto the picture; opening one would put a window on the user's screen.
    static void Shot(Form f,string name,FrameworkElement popup=null,bool top=false){
        f.Win.UpdateLayout();var box=(Viewbox)f.Win.Content;var panel=(FrameworkElement)box.Child;
        int w=(int)panel.ActualWidth,h=(int)Math.Ceiling(panel.ActualHeight);
        var v=new DrawingVisual();
        using(var c=v.RenderOpen()){
            c.DrawRectangle(new VisualBrush(panel){Stretch=Stretch.None},null,new Rect(0,0,w,h));
            if(popup!=null){
                popup.Measure(new Size(500,900));popup.Arrange(new Rect(popup.DesiredSize));popup.UpdateLayout();
                double x=top?480-popup.ActualWidth:20,y=top?176:h-66-popup.ActualHeight;
                c.DrawRectangle(new VisualBrush(popup){Stretch=Stretch.None},null,new Rect(x,y,popup.ActualWidth,popup.ActualHeight));
            }
        }
        var rt=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);rt.Render(v);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(rt));
        using(var s=File.Create(Path.Combine(folder,name+".png")))enc.Save(s);
        var go=f.Get<Button>("Go");
        Assert(go.TranslatePoint(new Point(0,go.ActualHeight),panel).Y<=h-15,"not_clipped_"+name[0]);
    }
    static void PolicyTests(){
        var p=new RetryPolicy();
        Assert(p.Need(true,false,false,0)&&!p.Need(false,true,false,0),"initial");
        Assert(!p.Need(true,true,false,2)&&!p.Need(true,true,true,0),"busy_or_paused");
        Assert(!p.Need(true,true,false,1)&&p.Need(false,true,false,0)&&!p.Need(true,false,false,0),"after_drop");
        foreach(int n in new[]{5,15,30,60,60})Assert(p.Delay(651)==n,"redial_"+n);
        Assert(p.Delay(691)==300&&!p.Blocked,"proven_credentials_keep_trying");
        p=new RetryPolicy();
        foreach(int n in new[]{5,5,10,10,15,15,30,60,60})Assert(p.Delay(678)==n,"startup_"+n);
        Assert(p.Delay(691)==30&&p.Delay(691)==90&&!p.Blocked&&p.Delay(691)==0&&p.Blocked,"three_denials");
        p=new RetryPolicy();Assert(!p.GiveUp(false,299)&&p.GiveUp(false,300)&&!p.GiveUp(true,9999),"five_minutes");
        var data=Ras.Settings("WAN Miniport (PPPOE)");
        // As read while the RasMan service is stopped, which is normal right after boot.
        var asSystem=(byte[])data.Clone();Array.Clear(asSystem,1892,34);
        Assert(Ras.IsBroadband(data)&&Ras.IsBroadband(asSystem),"blank_device_type_is_broadband");
        Assert(!Ras.IsPppoe("vpn","WAN Miniport (PPPOE)")&&!Ras.IsPppoe("","WAN Miniport (IKEv2)"),"vpn_is_not_broadband");
        Assert(data.Length==6724&&BitConverter.ToInt32(data,3496)==5,"entry_layout");
        // The window (administrator) must be able to stop and exclude the worker (SYSTEM).
        using(var signal=Worker.NewSignal(@"Local\YangMieh.PPPoEDialer.Test."+Guid.NewGuid().ToString("N")))using(var gate=Ras.NewGate(Guid.NewGuid())){
            var admins=new System.Security.Principal.SecurityIdentifier("S-1-5-32-544");
            Func<System.Security.AccessControl.NativeObjectSecurity,int> mask=x=>((System.Security.AccessControl.CommonObjectSecurity)x).GetAccessRules(true,false,admins.GetType())
                .Cast<System.Security.AccessControl.AccessRule>().Where(r=>r.IdentityReference.Equals(admins)).Select(r=>r is System.Security.AccessControl.MutexAccessRule?
                (int)((System.Security.AccessControl.MutexAccessRule)r).MutexRights:(int)((System.Security.AccessControl.EventWaitHandleAccessRule)r).EventWaitHandleRights).FirstOrDefault();
            Assert(mask(signal.GetAccessControl())==0x1F0003&&mask(gate.GetAccessControl())==0x1F0001,"administrators_control_worker_objects");
        }
        var dial=Ras.Params(new Profile{Name="x"},"abc","!TEST!");Assert(dial.Length==2120&&dial[1034]==97&&dial[1548]==33,"dial_layout");
        bool over=false;try{Ras.Params(new Profile{Name="x"},"abc",new string('X',257));}catch(Exception){over=true;}Assert(over,"no_overflow");
        Assert(!new Options{Remember=false,Auto=true,Retry=true}.Enabled&&new Options{Remember=true,Auto=true}.Enabled,"enabled_needs_remember");
    }
    // Simulated clock: the real loop, without waiting.
    sealed class Sim {
        public Options O;public bool Paused;public int State;public Queue<int> Codes=new Queue<int>();public int Default;
        public DateTime Clock=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);public List<double> At=new List<double>();public Live L=new Live();
        public Action<Sim> Tick;public bool Stop;public double Limit=7200;public Exception Throw;
        public double T {get{return (Clock-new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;}}
        public string Run(){
            return Worker.Loop(new Worker.Steps{Read=()=>O,Paused=()=>Paused,Line=()=>State,Now=()=>Clock,Save=v=>{},
                Dial=p=>{At.Add(T);if(Throw!=null)throw Throw;int c=Codes.Count>0?Codes.Dequeue():Default;Clock=Clock.AddSeconds(1);if(c!=0)throw new DialError(c,"x");State=1;},
                Wait=ms=>{if(ms>0)Clock=Clock.AddMilliseconds(ms);if(Tick!=null)Tick(this);return Stop||T>Limit;}},L);
        }
    }
    static Options Opt(bool auto,bool retry){return new Options{Item=new Profile{Name="x",Shared=true,Id=Guid.NewGuid()},Remember=true,Auto=auto,Retry=retry};}
    static void WorkerTests(){
        var s=new Sim{O=Opt(true,false)};foreach(int c in new[]{711,678,651,678})s.Codes.Enqueue(c);
        Assert(s.Run()=="connected"&&s.At.Count==5&&s.L.LastCode==0,"boot_survives_early_failures_without_redial");
        s=new Sim{O=Opt(true,false),Default=678};
        Assert(s.Run()=="gave_up"&&s.T>=300&&s.T<400&&s.L.LastCode==678&&s.L.Phase==0,"boot_gives_up_after_five_minutes");
        s=new Sim{O=Opt(true,true),Default=678};
        Assert(s.Run()=="stopped"&&s.At.Last()>7000,"redial_never_gives_up");
        s=new Sim{O=Opt(true,true),Default=691};
        Assert(s.Run()=="gave_up"&&s.At.Count==3&&s.At[2]>=120&&!s.Paused&&s.L.LastCode==691,"denied_three_times_without_pausing");
        s=new Sim{O=Opt(true,true)};s.Codes.Enqueue(691);s.Codes.Enqueue(0);s.Tick=x=>{if(x.State==1)x.Stop=true;};
        s.Run();Assert(s.At.Count==2&&s.L.LastCode==0,"lingering_session_recovers");
        s=new Sim{O=Opt(true,true),Paused=true};Assert(s.Run()=="paused"&&s.At.Count==0,"disconnect_survives_restart");
        s=new Sim{O=Opt(true,true)};bool dropped=false;s.Tick=x=>{if(x.State==1&&!dropped){dropped=true;x.State=0;}else if(x.State==1&&x.At.Count==2)x.Stop=true;};
        s.Run();Assert(s.At.Count==2,"redial_after_drop");
        s=new Sim{O=Opt(false,true),Limit=600};s.Run();Assert(s.At.Count==0,"redial_only_waits_for_first_connection");
        s=new Sim{O=Opt(true,true),State=1};s.Tick=x=>{x.Paused=true;};Assert(s.Run()=="paused"&&s.At.Count==0,"pause_while_connected");
        s=new Sim{O=Opt(true,true),State=2};s.Limit=30;s.Run();Assert(s.At.Count==0,"waits_for_other_dialer");
        s=new Sim{O=Opt(true,false),Throw=new IOException("locked")};Assert(s.Run()=="gave_up"&&s.At.Count>5&&!s.Paused,"unreadable_settings_retry");
        s=new Sim{O=null};Assert(s.Run()=="disabled","no_settings");
    }
    static void VaultTests(){
        var pair=new DialCredentials("sample@example.invalid","mock-secret 中文 !TEST! ");
        foreach(bool machine in new[]{false,true}){
            string label=machine?"shared_":"personal_";
            var profile=new Profile{Name="測試",Id=Guid.NewGuid(),Shared=machine};var store=new CredentialStore(folder,machine);
            var acl=CredentialStore.Permissions(machine);CredentialStore.CheckAccess(acl,machine);
            Assert(acl.AreAccessRulesProtected,label+"private_acl");
            acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier("S-1-1-0"),
                System.Security.AccessControl.FileSystemRights.Read,System.Security.AccessControl.AccessControlType.Allow));
            bool bad=false;try{CredentialStore.CheckAccess(acl,machine);}catch(UnauthorizedAccessException){bad=true;}Assert(bad,label+"reject_broad_acl");
            var blob=store.Protect(profile,pair);var saved=store.Unprotect(profile,blob);
            Assert(saved.Account==pair.Account&&saved.Password==pair.Password,label+"roundtrip");
            Assert(!System.Text.Encoding.Unicode.GetString(blob).Contains("mock-secret"),label+"no_plaintext");
            bad=false;try{store.Unprotect(new Profile{Shared=machine,Id=Guid.NewGuid()},blob);}catch(System.Security.Cryptography.CryptographicException){bad=true;}Assert(bad,label+"wrong_profile");
            blob[blob.Length-1]^=1;bad=false;try{store.Unprotect(profile,blob);}catch(System.Security.Cryptography.CryptographicException){bad=true;}Assert(bad,label+"tamper");
            if(machine&&!Options.Admin){Program.Log("test_machine_disk_needs_admin",1);continue;}
            var disk=new CredentialStore(Path.Combine(folder,label),machine);
            Assert(disk.Load(profile)==null,label+"empty");disk.Save(profile,pair);Assert(disk.Required(profile).Password==pair.Password,label+"disk");
            disk.Save(profile,new DialCredentials(pair.Account,"mock-secret-2"));Assert(disk.Required(profile).Password=="mock-secret-2",label+"update");
            disk.Forget();Assert(disk.Load(profile)==null,label+"forget");
        }
    }
    // The eight states of the approved design.
    static void StateTests(){
        var s=new FakeBackend();var f=Show(s);
        Assert(T(f,"Title")=="尚未連線"&&Go(f)=="連線並儲存"&&On(f,"Auto")&&On(f,"Retry")&&On(f,"Remember")&&T(f,"Last")=="尚未執行","first_use");
        Assert(Boot(f.BuildAdvanced()).IsChecked==true&&T(f,"Hint").Contains("不用登入"),"before_signin_is_default");
        Assert(f.Get<Button>("Change").IsVisible&&f.Get<Button>("Change").IsEnabled,"change_always_visible");
        Assert(!Row(f.BuildAdvanced(),"Disconnect").IsEnabled&&!Row(f.BuildAdvanced(),"Forget").IsEnabled,"nothing_to_disconnect");
        Shot(f,"1_first");Close(f);

        s=new FakeBackend();s.Add("寬頻連線",false,"user@example");f=Show(s);
        Assert(T(f,"Title")=="尚未連線"&&f.Get<TextBox>("User").Text=="user@example"&&T(f,"Sub").Contains("已找到"),"existing_account_filled");
        Shot(f,"2_existing");Close(f);

        s=new FakeBackend();s.Add("別條",false,"other@example");s.Up=s.Add("寬頻連線",false,"user@example");f=Show(s);
        Assert(T(f,"Title")=="已連線"&&f.Get<TextBox>("User").Text=="user@example"&&Go(f)=="儲存設定"&&f.Get<TextBlock>("Note").IsVisible,"online_entry_selected");
        Shot(f,"3_online");Close(f);

        s=new FakeBackend();var p=s.Add("寬頻連線",true,"user@example");s.Configure(p);s.Worker=true;
        s.Lives[true]=new Live{Attempt=2};s.Lives[true].Waiting(678,10);f=Show(s);
        Assert(T(f,"Title")=="正在自動連線"&&T(f,"Sub").Contains("678")&&T(f,"Sub").Contains("第 3 次")&&Go(f)=="停止連線"&&T(f,"Last")=="進行中"&&!f.Get<Button>("Change").IsEnabled,"worker_progress_visible");
        Shot(f,"4_dialing");
        Click(f.Get<Button>("Go"));Until(()=>T(f,"Title")=="已停止這次連線","stop_once");
        Assert(!s.Worker&&!s.Paused(true)&&s.Dials==0&&T(f,"Sub").Contains("下次開機仍會"),"stop_keeps_next_boot");Close(f);

        s=new FakeBackend();p=s.Add("寬頻連線",true,"user@example");s.Configure(p);s.Lives[true].Done(691);f=Show(s);
        Assert(T(f,"Title")=="帳號或密碼不正確"&&Go(f)=="重新連線"&&T(f,"Last").Contains("691"),"denied_state");
        Shot(f,"5_denied");Close(f);

        s=new FakeBackend();p=s.Add("寬頻連線",true,"user@example");s.Add("寬頻連線 2",false,"shop@example");s.Add("沒帳號",false);
        s.Configure(p);s.Up=p;s.Lives[true].Done(0);f=Show(s);
        var pick=f.BuildPicker();Shot(f,"6_picker",pick,true);
        Func<int,string> second=i=>((TextBlock)((StackPanel)Row(pick,"Pick",i).Content).Children[1]).Text;
        Assert(second(0)=="帳號 user@example · 已連線"&&second(1)=="帳號 shop@example · 未連線"&&second(2).StartsWith("未存帳號"),"picker_lists_accounts");
        Click(Row(pick,"Pick",1));Assert(f.Get<TextBox>("User").Text=="shop@example"&&f.Get<PasswordBox>("Secret").Password=="","pick_other");
        Click(Row(f.BuildPicker(),"PickNew"));Assert(f.Get<TextBox>("User").Text=="","pick_new");
        Click(Row(f.BuildPicker(),"Pick",0));Assert(f.Get<PasswordBox>("Secret").Password=="good","pick_back");
        Shot(f,"7_advanced",f.BuildAdvanced());
        Click(Row(f.BuildAdvanced(),"Disconnect"));Until(()=>T(f,"Title")=="已中斷連線","disconnected");
        Assert(s.Up==null&&s.Paused(true)&&!s.Worker&&!On(f,"Auto")&&!On(f,"Retry")&&Go(f)=="連線並儲存","disconnect_turns_auto_off");
        Shot(f,"8_disconnected");Close(f);
        // Reopened later: still off, then connecting restores both choices.
        f=Show(s);Assert(T(f,"Title")=="已中斷連線"&&!On(f,"Auto"),"disconnect_remembered");
        Click(f.Get<Button>("Go"));Until(()=>s.Applies==1&&!f.Win.IsVisible,"reconnect");
        Assert(!s.Paused(true)&&s.Saves[true].Auto&&s.Saves[true].Retry&&s.Up!=null&&On(f,"Auto")&&On(f,"Retry"),"connect_turns_auto_on");Close(f);
    }
    static void FlowTests(){
        var s=new FakeBackend();var f=Show(s);var user=f.Get<TextBox>("User");var pass=f.Get<PasswordBox>("Secret");var show=f.Get<CheckBox>("ShowPass");
        Click(f.Get<Button>("Go"));Assert(T(f,"Sub").Contains("帳號"),"empty_user");
        user.Text="user@example";Click(f.Get<Button>("Go"));Assert(T(f,"Sub").Contains("密碼")&&s.Dials==0,"empty_password");
        pass.Password="bad";show.IsChecked=true;Assert(f.Get<TextBox>("VisibleSecret").Text=="bad","reveal");show.IsChecked=false;Assert(pass.Password=="bad","hide");
        Click(f.Get<Button>("Go"));Until(()=>T(f,"Title")=="帳號或密碼不正確","manual_denied");
        Until(()=>Go(f)=="重新連線","retry_label");
        Assert(s.Applies==0&&s.Stored==0&&s.Book.Count==1&&f.Win.IsVisible,"denied_saves_nothing");
        pass.Password="good";Click(f.Get<Button>("Go"));Until(()=>s.Applies==1&&!f.Win.IsVisible,"first_connect");
        Assert(s.Book.Count==1&&s.Book[0].Shared&&s.Saves[true].Auto&&s.Saves[true].Retry&&s.Vault[true].Value.Password=="good","creates_shared_and_saves");
        f.Restore();Assert(T(f,"Title")=="已連線"&&Go(f)=="儲存設定","shown_connected");
        // Already connected: new credentials and settings are saved without touching the line.
        int dials=s.Dials;pass.Password="newer";Click(f.Get<Button>("Go"));Until(()=>s.Applies==2,"save_while_connected");
        Until(()=>T(f,"Sub").Contains("設定已儲存"),"saved_message");
        Assert(s.Dials==dials&&s.Hangs==0&&s.Vault[true].Value.Password=="newer"&&f.Win.IsVisible,"no_interruption");
        // Cleared by hand while connected.
        Toggle(f.Get<CheckBox>("Auto"));Toggle(f.Get<CheckBox>("Retry"));Click(f.Get<Button>("Go"));Until(()=>s.Applies==3,"save_off");
        Assert(!s.Saves[true].Enabled&&s.Up!=null,"turned_off");
        Click(Row(f.BuildAdvanced(),"Forget"));Assert(s.Vault.Count==0&&user.Text=="","forget");
        Close(f);

        // A personal entry online, default options: keep it, add the start-up counterpart.
        s=new FakeBackend();s.Up=s.Add("寬頻連線",false,"user@example");f=Show(s);
        f.Get<PasswordBox>("Secret").Password="good";Click(f.Get<Button>("Go"));Until(()=>s.Applies==1,"convert");
        Assert(s.Book.Count==2&&s.Book[1].Name=="寬頻連線（開機）"&&s.Book[1].Shared&&s.Saves[true].Item==s.Book[1]&&s.Dials==0&&s.Up==s.Book[0],"counterpart_created");
        Until(()=>T(f,"Sub").Contains("下次開機改用"),"counterpart_explained");Shot(f,"9_converted");
        // And back to personal mode: reuse the original.
        Click(Boot(f.BuildAdvanced()),false);Assert(T(f,"Hint").StartsWith("登入 Windows 後"),"after_signin_hint");
        Click(f.Get<Button>("Go"));Until(()=>s.Applies==2,"convert_back");Assert(s.Book.Count==2&&s.Saves[false].Item==s.Book[0]&&!s.Saves.ContainsKey(true),"original_reused");Close(f);

        // Another administrator approved UAC: personal mode is refused with a way out.
        s=new FakeBackend{Same=false};f=Show(s);Click(Boot(f.BuildAdvanced()),false);f.Get<TextBox>("User").Text="u";f.Get<PasswordBox>("Secret").Password="good";
        Click(f.Get<Button>("Go"));Assert(T(f,"Sub").Contains("進階")&&s.Dials==0,"other_admin");Close(f);

        // One-time connection.
        s=new FakeBackend();f=Show(s);Toggle(f.Get<CheckBox>("Remember"));
        Assert(!On(f,"Auto")&&!f.Get<CheckBox>("Auto").IsEnabled&&Go(f)=="連線","one_time");Close(f);

        // Stop during a manual dial.
        s=new FakeBackend{Gate=new System.Threading.ManualResetEvent(false)};f=Show(s);f.Get<TextBox>("User").Text="u";f.Get<PasswordBox>("Secret").Password="good";
        Click(f.Get<Button>("Go"));Until(()=>s.Pending&&Go(f)=="停止連線","manual_dialing");
        Click(f.Get<Button>("Go"));Until(()=>T(f,"Title")=="已停止這次連線","manual_stopped");Assert(s.Applies==0&&s.Up==null,"stop_saves_nothing");Close(f);
        Assert(Form.Suggest(new List<Profile>{new Profile{Name="寬頻連線"}},"寬頻連線")=="寬頻連線 2","collision");
    }
    static void Click(CheckBox c,bool value){if((c.IsChecked==true)!=value)Toggle(c);}
    // Personal mode: the task opens the window, which fills in the credentials and presses the button.
    static void LoginTests(){
        var s=new FakeBackend();var p=s.Add("寬頻連線",false,"user@example");s.Configure(p);
        var f=Show(s,true);Until(()=>s.Dials==1&&!f.Win.IsVisible,"login_dials_and_hides");
        Assert(s.Up==p&&s.Lives[false].LastCode==0&&s.Lives[false].LastTime!=DateTime.MinValue&&s.Applies==0,"login_recorded");
        var menu=f.tray.Menu;Assert(menu.Items.Count==2&&menu.Items[1].Text=="結束"&&menu.Items[0].Text=="連線狀態：已連線","tray_menu");
        s.Up=null;f.TestPulse();Until(()=>s.Dials==2&&s.Up==p,"login_redial");Close(f);

        s=new FakeBackend();p=s.Add("寬頻連線",false,"user@example");s.Configure(p,true,false);s.Isp=(u,x)=>s.Dials<3?678:0;
        f=Show(s,true);Until(()=>s.Dials==1&&T(f,"Sub").Contains("678"),"login_failure_visible");
        Assert(Go(f)=="停止連線"&&!s.Paused(false),"login_can_stop");
        f.TestPulse();Until(()=>s.Dials==2&&!f.TestBusy,"login_retry_without_redial");f.TestPulse();Until(()=>s.Up!=null&&!f.Win.IsVisible,"login_retry_connects");Close(f);

        s=new FakeBackend();p=s.Add("寬頻連線",false,"user@example");s.Configure(p,true,true,"bad");
        f=Show(s,true);Until(()=>s.Dials==1&&!f.TestBusy,"login_denied_1");f.TestPulse();Until(()=>s.Dials==2&&!f.TestBusy,"login_denied_2");f.TestPulse();Until(()=>s.Dials==3&&!f.TestBusy,"login_denied_3");
        f.TestPulse();Assert(s.Dials==3&&!s.Paused(false)&&T(f,"Title")=="帳號或密碼不正確"&&T(f,"Sub").Contains("下次開機"),"login_denied_stops_without_pause");Close(f);

        s=new FakeBackend();p=s.Add("寬頻連線",false,"user@example");s.Configure(p);s.PausedSet.Add(false);
        f=Show(s,true);f.TestPulse();Assert(s.Dials==0&&T(f,"Title")=="已中斷連線","login_paused");Close(f);

        s=new FakeBackend();p=s.Add("寬頻連線",false,"user@example");s.Configure(p);var keep=s.Vault[false];s.Vault.Clear();
        f=Show(s,true);Assert(s.Dials==0&&Go(f)=="停止連線","login_vault_busy");s.Vault[false]=keep;f.TestPulse();
        Until(()=>s.Up!=null&&f.Get<PasswordBox>("Secret").Password=="good","login_vault_recovers");Close(f);

        s=new FakeBackend();p=s.Add("寬頻連線",false,"user@example");s.Configure(p);f=Show(s);f.TestPulse();
        Assert(s.Dials==0&&s.Ensures==1,"manual_open_never_dials");
        f.Win.Close();Assert(!f.Win.IsVisible,"x_to_tray");f.Restore();Assert(f.Win.IsVisible,"restore");Close(f);
    }
}
sealed partial class Form {
    internal void TestPulse(){due=0;nextPoll=0;var t=Poll();}
    internal bool TestStarted {get{return started;}}
    internal bool TestBusy {get{return busy;}}
    internal bool TestStopped {get{return exiting&&!clock.IsEnabled&&tray.Menu.IsDisposed;}}
}
