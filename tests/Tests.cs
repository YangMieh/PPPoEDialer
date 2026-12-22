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
        Form.Validate("測試","sample@example.invalid","",true);
        Assert(true,"saved_handle_allowed");
        w.Close();
        File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS "+count+" version "+Program.VERSION);
        return 0;
    }
}