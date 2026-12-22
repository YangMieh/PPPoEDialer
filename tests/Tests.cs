using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class Tests {
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd,IntPtr dc,uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr insert,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out RECT rect);
    struct RECT { public int Left,Top,Right,Bottom; }
    static int count;
    static void Assert(bool result,string label){Program.Log("check_"+label,result?0:1);if(!result)throw new Exception(label);count++;}
    [STAThread] public static int Main(string[] args){
        string folder=Path.GetFullPath(args[0]);
        try{
            Program.StartLog(folder);
            System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall=false;
            var app=new Application();
            return Run(folder);
        }catch(Exception ex){
            File.WriteAllText(Path.Combine(folder,"error.txt"),ex.ToString());
            return 1;
        }
    }
    public static int Run(string folder){
        RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
        var f=new Form(true);var w=f.Win;
        w.ShowInTaskbar=false;w.ShowActivated=false;w.WindowStartupLocation=WindowStartupLocation.Manual;
        w.Left=-5000;w.Top=-5000;w.Show();w.UpdateLayout();
        IntPtr hwnd=new WindowInteropHelper(w).Handle;SetWindowPos(hwnd,IntPtr.Zero,-5000,-5000,0,0,0x15);
        var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);
        RECT r;GetWindowRect(hwnd,out r);
        using(var bitmap=new Bitmap(r.Right-r.Left,r.Bottom-r.Top,System.Drawing.Imaging.PixelFormat.Format32bppRgb)){
            using(var g=Graphics.FromImage(bitmap)){
                IntPtr h=g.GetHdc();bool ok=PrintWindow(hwnd,h,2);g.ReleaseHdc(h);Program.Log("printwindow",ok?0:1);
            }
            bitmap.Save(Path.Combine(folder,"window.png"),ImageFormat.Png);
        }
        var panel=(FrameworkElement)w.Content;
        var from=PresentationSource.FromVisual(w).CompositionTarget.TransformToDevice;
        var rt=new RenderTargetBitmap((int)(panel.ActualWidth*from.M11),(int)(panel.ActualHeight*from.M22),96*from.M11,96*from.M22,PixelFormats.Pbgra32);
        var surface=new DrawingVisual();
        using(var ctx=surface.RenderOpen()){ctx.DrawRectangle(w.Background,null,new Rect(0,0,panel.ActualWidth,panel.ActualHeight));ctx.DrawRectangle(new VisualBrush(panel){Stretch=Stretch.None},null,new Rect(0,0,panel.ActualWidth,panel.ActualHeight));}
        rt.Render(surface);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(rt));
        using(var s=File.Create(Path.Combine(folder,"view.png"))){enc.Save(s);}
        var auto=f.Get<CheckBox>("Auto");var boot=f.Get<CheckBox>("Boot");var retry=f.Get<CheckBox>("Retry");
        var show=f.Get<CheckBox>("ShowPass");var keep=f.Get<CheckBox>("Remember");
        var pass=f.Get<PasswordBox>("Secret");var clear=f.Get<TextBox>("VisibleSecret");
        var user=f.Get<TextBox>("User");var msg=f.Get<TextBlock>("Status");
        Assert(!show.IsChecked.Value&&keep.IsChecked.Value&&auto.IsChecked.Value&&!boot.IsChecked.Value&&retry.IsChecked.Value,"defaults");
        var primary=f.Get<Button>("Go");
        Assert(primary.TranslatePoint(new System.Windows.Point(0,primary.ActualHeight),w).Y<=w.ActualHeight-6,"actions_not_clipped");
        var a=show.TranslatePoint(new System.Windows.Point(),w);var b=keep.TranslatePoint(new System.Windows.Point(),w);
        Assert(Math.Abs(a.Y-b.Y)<1&&b.X>=a.X+show.ActualWidth&&b.X+keep.ActualWidth<w.ActualWidth,"adjacent");
        f.Submit().GetAwaiter().GetResult();Assert(msg.Text.Contains("帳號"),"empty_user");
        user.Text="sample@example.invalid";f.Submit().GetAwaiter().GetResult();Assert(msg.Text.Contains("密碼"),"empty_password");
        pass.Password="mock-secret";show.IsChecked=true;
        Assert(clear.Text=="mock-secret"&&clear.IsVisible&&!pass.IsVisible,"reveal");
        show.IsChecked=false;Assert(clear.Text==""&&pass.Password=="mock-secret","hide");
        boot.IsChecked=true;Assert(boot.IsChecked==true&&user.Text.Length>0&&pass.Password=="mock-secret"&&f.Get<TextBlock>("Hint").Text.Contains("所有使用者"),"boot_keeps_input");
        auto.IsChecked=false;Assert(!boot.IsEnabled&&!boot.IsChecked.Value,"no_boot");
        auto.IsChecked=true;boot.IsChecked=true;keep.IsChecked=false;
        Assert(!auto.IsEnabled&&!retry.IsEnabled&&!retry.IsChecked.Value&&!boot.IsEnabled&&!auto.IsChecked.Value&&!boot.IsChecked.Value,"one_time_only");
        f.Submit().GetAwaiter().GetResult();Assert(msg.Text.Contains("模擬"),"mock_submission");
        keep.IsChecked=true;Assert(auto.IsEnabled&&retry.IsEnabled&&!auto.IsChecked.Value,"saved_opt_in");
        f.Get<RadioButton>("Existing").IsChecked=true;
        Assert(user.Text==""&&pass.Password==""&&f.Get<ComboBox>("Choices").IsVisible,"change_entry");
        var p=new Profile{Name="寬頻連線"};Assert(Form.Suggest(new System.Collections.Generic.List<Profile>{p},p.Name)=="寬頻連線 2","collision");
        var plan=new RetryPolicy();
        Assert(plan.Need(true,false,false,0)&&!plan.Need(false,true,false,0),"initial");
        Assert(!plan.Need(true,true,false,2)&&!plan.Need(true,true,true,0),"busy_pause");
        Assert(!plan.Need(true,true,false,1)&&plan.Need(false,true,false,0)&&!plan.Need(true,false,false,0),"disconnect");
        foreach(int n in new[]{5,15,30,60,60})Assert(plan.Delay(651)==n,"delay_"+n);
        plan.Connected();Assert(plan.Delay(651)==5,"reset");
        Assert(plan.Delay(691)==0&&!plan.Need(true,true,false,0),"auth_halt");
        var data=Ras.Settings("WAN Miniport (PPPOE)");
        Assert(data.Length==6724&&BitConverter.ToInt32(data,3496)==5&&System.Text.Encoding.Unicode.GetString(data,1892,10)=="PPPoE","pppoe");
        var dial=Ras.Params(p,"abc","!TEST!");
        Assert(dial.Length==2120&&dial[1034]==97&&dial[1548]==33,"dial_layout");
        bool over=false;try{Ras.Params(p,"abc",new string('X',257));}catch{over=true;}Assert(over,"no_overflow");
        var saved=new Options{Remember=false,Auto=true,Retry=true};
        Assert(!saved.Enabled,"no_task_without_remember");
        saved.Remember=true;Assert(saved.Enabled,"task_with_remember");
        Assert(new Options{Remember=true,Auto=false,Retry=false}.Enabled==false,"save_only");
        bool empty=false;
        try{Form.Validate("測試","sample@example.invalid","");}catch(Exception){empty=true;}
        Assert(empty,"empty_password_rejected");
        VaultTests(folder);
        TrayTests(folder);
        w.Close();
        File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS "+count+" version "+Program.VERSION);
        return 0;
    }

    static void WaitUntil(Func<bool> done,int limit){
        var frame=new DispatcherFrame();
        var sw=System.Diagnostics.Stopwatch.StartNew();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(25)};
        timer.Tick+=delegate{if(done()||sw.ElapsedMilliseconds>=limit)frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);timer.Stop();
        if(!done())throw new TimeoutException("UI condition timed out");
    }
    static void Render(Window w,string path){
        w.UpdateLayout();
        var panel=(FrameworkElement)w.Content;
        var rt=new RenderTargetBitmap((int)panel.ActualWidth,(int)panel.ActualHeight,96,96,PixelFormats.Pbgra32);
        var surface=new DrawingVisual();
        using(var ctx=surface.RenderOpen()){
            ctx.DrawRectangle(w.Background,null,new Rect(0,0,panel.ActualWidth,panel.ActualHeight));
            ctx.DrawRectangle(new VisualBrush(panel){Stretch=Stretch.None},null,new Rect(0,0,panel.ActualWidth,panel.ActualHeight));
        }
        rt.Render(surface);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(rt));
        using(var stream=File.Create(path))enc.Save(stream);
    }
    static void VaultTests(string folder){
        var pair=new DialCredentials("sample@example.invalid","mock-secret 中文 !TEST! ");
        foreach(bool machine in new[]{false,true}){
            string label=machine?"shared_":"personal_";
            var profile=new Profile{Name="測試",Id=Guid.NewGuid(),Shared=machine};
            var store=new CredentialStore(folder,machine);
            var acl=CredentialStore.Permissions(machine);
            CredentialStore.CheckAccess(acl,machine);
            Assert(acl.AreAccessRulesProtected,label+"private_acl");
            acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                new System.Security.Principal.SecurityIdentifier("S-1-1-0"),System.Security.AccessControl.FileSystemRights.Read,
                System.Security.AccessControl.AccessControlType.Allow));
            bool refused=false;
            try{CredentialStore.CheckAccess(acl,machine);}catch(UnauthorizedAccessException){refused=true;}
            Assert(refused,label+"reject_broad_acl");
            var blob=store.Protect(profile,pair);
            var saved=store.Unprotect(profile,blob);
            Assert(saved.Account==pair.Account&&saved.Password==pair.Password,label+"dpapi_roundtrip");
            Assert(!System.Text.Encoding.Unicode.GetString(blob).Contains("mock-secret"),label+"no_plaintext");
            var wrong=new Profile{Shared=machine,Id=Guid.NewGuid()};
            bool bad=false;
            try{store.Unprotect(wrong,blob);}catch(System.Security.Cryptography.CryptographicException){bad=true;}
            Assert(bad,label+"reject_wrong_profile");
            blob[blob.Length-1]^=1;bad=false;
            try{store.Unprotect(profile,blob);}catch(System.Security.Cryptography.CryptographicException){bad=true;}
            Assert(bad,label+"reject_tamper");
            if(machine){
                int dials=0;
                byte[] packet=store.Protect(profile,pair);
                Worker.DialStored(profile,q=>store.Unprotect(q,packet),(q,u,pw)=>{
                    Assert(q==profile&&u==pair.Account&&pw==pair.Password,"boot_uses_explicit_pair");dials++;
                });
                bool stopped=false;
                try{Worker.DialStored(profile,q=>store.Unprotect(q,blob),delegate{dials++;});}
                catch(System.Security.Cryptography.CryptographicException){stopped=true;}
                Assert(stopped&&dials==1,"boot_rejects_corrupt_pair");
                if(!Options.Admin){Program.Log("test_machine_disk_needs_admin",1);continue;}
            }
            var disk=new CredentialStore(Path.Combine(folder,label),machine);
            Assert(disk.Load(profile)==null,label+"empty");
            disk.Save(profile,pair);
            Assert(disk.Required(profile).Password==pair.Password,label+"disk_read");
            disk.Save(profile,new DialCredentials(pair.Account,"mock-secret-2"));
            Assert(disk.Required(profile).Password=="mock-secret-2",label+"disk_update");
            disk.Forget();
            Assert(disk.Load(profile)==null,label+"forget");
        }
    }
    static void TrayTests(string folder){
        var f=new Form(true);
        var w=f.Win;
        w.ShowInTaskbar=false;w.ShowActivated=false;w.WindowStartupLocation=WindowStartupLocation.Manual;
        w.Left=-5000;w.Top=-5000;
        int calls=0,state=0;
        bool paused=false;
        var p=new Profile{Name="寬頻連線",Id=Guid.NewGuid()};
        var o=new Options{Item=p,Remember=true,Auto=true,Retry=true};
        f.ReadPersonal=()=>o;f.IsPaused=()=>paused;f.PauseDial=delegate{paused=true;};
        f.StateOf=profile=>state;
        var pending=new System.Threading.Tasks.TaskCompletionSource<bool>();
        var time=new System.Diagnostics.Stopwatch();
        long dialAt=-1;
        int clicks=0,loads=0;
        var go=f.Get<Button>("Go");var field=f.Get<PasswordBox>("Secret");
        var user=f.Get<TextBox>("User");
        var testVault=new CredentialStore(Path.Combine(folder,"login"),false);
        testVault.Save(p,new DialCredentials("sample@example.invalid","mock-secret"));
        f.ReadSaved=profile=>{loads++;return testVault.Required(profile);};
        f.ConnectAsync=delegate(Profile item,string account,string password,bool changing){
            calls++;dialAt=time.ElapsedMilliseconds;
            Assert(item==p&&account=="sample@example.invalid"&&password=="mock-secret"&&!changing,"login_explicit_credentials");
            return pending.Task;
        };
        go.Click+=delegate{clicks++;Assert(user.Text=="sample@example.invalid"&&field.Password=="mock-secret"&&
            !f.Get<CheckBox>("ShowPass").IsChecked.Value&&go.Content.ToString()=="套用並連線","click_filled_masked");};
        f.MockSaved(p);
        Assert(f.Get<ComboBox>("Choices").SelectedItem==p,"selected_personal_profile");
        f.AttachTray(true);
        var menu=f.tray.Menu;
        Assert(menu.Items.Count==2&&menu.Items[1].Text=="結束"&&menu.Items[0].Text=="連線狀態：已斷線","tray_two_items");
        time.Start();w.Show();
        var msg=f.Get<TextBlock>("Status");
        WaitUntil(()=>calls>0,3000);
        Program.Log("test_dial_ms",(int)dialAt);
        Assert(w.IsVisible&&calls==1&&clicks==1&&loads==1&&dialAt<3000,"login_immediate_click");
        Assert(menu.Items[0].Text=="連線狀態：正在連線","tray_connecting");
        Render(w,Path.Combine(folder,"autofill.png"));
        using(var appIcon=System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location))
        using(var expected=appIcon.ToBitmap())
        using(var actual=f.tray.Picture.ToBitmap()){
            bool match=expected.Size==actual.Size;
            for(int x=0;match&&x<actual.Width;x++)
                for(int y=0;y<actual.Height;y++)
                    if(expected.GetPixel(x,y)!=actual.GetPixel(x,y)){match=false;break;}
            Assert(match,"tray_exe_pixels");
        }
        w.Close();
        Assert(!w.IsVisible&&w.IsLoaded,"x_hides_while_dialing");
        menu.Items[0].PerformClick();
        Assert(w.IsVisible,"tray_status_restores");
        f.Login();Assert(calls==1&&clicks==1,"no_duplicate_while_busy");
        state=1;pending.SetResult(true);
        WaitUntil(()=>!w.IsVisible,2000);
        Assert(menu.Items[0].Text=="連線狀態：已連線","success_hides_connected");
        menu.PerformLayout();
        menu.Size=menu.GetPreferredSize(System.Drawing.Size.Empty);
        using(var bm=new Bitmap(menu.Width,menu.Height)){
            menu.DrawToBitmap(bm,new Rectangle(0,0,bm.Width,bm.Height));
            bm.Save(Path.Combine(folder,"menu.png"),ImageFormat.Png);
        }
        f.Restore();
        f.Get<CheckBox>("ShowPass").IsChecked=true;
        Assert(f.Get<TextBox>("VisibleSecret").Text=="mock-secret","saved_password_reveal");
        w.Close();Assert(!w.IsVisible,"x_to_tray");
        Assert(field.Password=="mock-secret"&&f.Get<TextBox>("VisibleSecret").Text=="","remask_after_hide");
        f.Restore();
        f.Login();f.TestPulse();
        Assert(calls==1&&!w.IsVisible,"already_connected_no_dial");
        f.Restore();state=0;
        paused=true;f.Login();f.TestPulse();
        Assert(w.IsVisible&&calls==1&&msg.Text.Contains("暫停"),"paused_login");
        paused=false;
        var read=f.ReadSaved;
        f.ReadSaved=profile=>{throw new Exception("無法載入帳密");};
        f.Login();f.TestPulse();
        Assert(clicks==1&&calls==1&&msg.Text.Contains("無法載入"),"no_click_on_load_failure");
        f.ReadSaved=read;
        f.ConnectAsync=delegate{calls++;throw new DialError(651,"測試");};
        f.Login();
        Assert(calls==2&&clicks==2&&w.IsVisible&&msg.Text.Contains("651")&&msg.Text.Contains("5 秒"),"failure_visible_retry");
        f.DialSaved=delegate{calls++;throw new DialError(691,"測試");};
        f.TestPulse();f.TestPulse();
        Assert(calls==3&&paused&&w.IsVisible&&msg.Text.Contains("691"),"auth_stops");
        paused=false;o.Auto=false;
        f.Login();f.TestPulse();
        Assert(calls==3&&!w.IsVisible,"retry_only_waits");
        state=1;f.TestPulse();state=0;
        f.DialSaved=delegate{calls++;state=1;return System.Threading.Tasks.Task.FromResult(true);};
        f.TestPulse();
        Assert(calls==4&&!w.IsVisible&&menu.Items[0].Text.Contains("已連線"),"retry_after_disconnect");
        state=0;o.Auto=true;
        f.ReadSaved=profile=>{f.ReadPersonal=()=>null;return read(profile);};
        f.Login();f.TestPulse();
        Assert(calls==4&&w.IsVisible&&!paused,"changed_settings_cancel");
        f.ReadPersonal=()=>o;f.ReadSaved=read;
        user.Text="edited@example.invalid";f.Login();
        Assert(calls==4&&user.Text=="edited@example.invalid","no_overwrite_edits");
        menu.Items[1].PerformClick();
        Assert(!w.IsVisible&&menu.IsDisposed&&f.TestStopped,"exit_disposes_tray");
        f.TestPulse();Assert(calls==4,"exit_cancels_monitor");
        var second=new Form(true);
        var sw=second.Win;
        sw.ShowInTaskbar=false;sw.ShowActivated=false;sw.WindowStartupLocation=WindowStartupLocation.Manual;
        sw.Left=-5000;sw.Top=-5000;
        second.MockSaved(p);
        second.ReadPersonal=()=>o;second.IsPaused=()=>false;second.ReadSaved=read;
        second.StateOf=profile=>0;
        var busyDial=new System.Threading.Tasks.TaskCompletionSource<bool>();
        second.ConnectAsync=delegate{calls++;return busyDial.Task;};
        second.AttachTray(false);sw.Show();
        WaitUntil(()=>second.TestStarted,3000);
        Assert(calls==4,"manual_open_no_auto_submit");
        second.Login();
        Assert(calls==5,"busy_dial");
        sw.Close();Assert(!sw.IsVisible&&!second.tray.Menu.IsDisposed,"x_during_dial");
        second.Quit();busyDial.SetResult(true);
        WaitUntil(()=>second.tray.Menu.IsDisposed,2000);
        Assert(second.TestStopped&&second.tray.Menu.IsDisposed,"exit_after_pending_dial");
    }
}
sealed partial class Form {
    internal void MockSaved(Profile p){
        items.Add(p);choices.Items.Refresh();choices.SelectedItem=p;
        existing.IsChecked=true;
    }
    internal void TestPulse(){due=0;nextPoll=0;Poll().GetAwaiter().GetResult();}
    internal bool TestStarted {get{return started;}}
    internal bool TestStopped {get{return exiting&&!clock.IsEnabled;}}
}
