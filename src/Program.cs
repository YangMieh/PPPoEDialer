using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Reflection;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Security.Principal;
using System.Runtime.InteropServices;

[assembly:AssemblyVersion(Program.VERSION+".0")]
[assembly:AssemblyFileVersion(Program.VERSION+".0")]
[assembly:AssemblyProduct("寬頻自動撥號")]
[assembly:AssemblyTitle("PPPoE Dialer")]
[assembly:AssemblyCompany("YangMieh")]
static class Program {
    public const string VERSION="1.0.1";
    static string logfile;
    public static void Log(string what,int code){
        try{lock(typeof(Program))File.AppendAllText(logfile,"{\"time\":\""+DateTime.Now.ToString("o")+"\",\"version\":\""+VERSION+"\",\"event\":\""+what+"\",\"code\":"+code+"}\r\n",Encoding.UTF8);}catch{}
    }
    [STAThread] public static int Main(string[] args){
        string mode=args.FirstOrDefault()??"";
        bool test=mode=="--test";
        bool system=WindowsIdentity.GetCurrent().IsSystem;
        try{
            var folder=test?Path.GetFullPath(args[1]):Path.Combine(Environment.GetFolderPath(system?Environment.SpecialFolder.ProgramFiles:Environment.SpecialFolder.LocalApplicationData),"YangMieh.PPPoEDialer","logs");
            Directory.CreateDirectory(folder);
            logfile=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd-HHmmssfff")+"-"+Process.GetCurrentProcess().Id+".jsonl");
            Log("start",0);
            if(mode=="--boot"||mode=="--login"){Worker.Run(mode=="--boot");return 0;}
            if(system)return 2;
            var app=new Application();
            if(test)return Tests.Run(folder);
            var f=new Form(false,mode=="--setup");
            app.Run(f.Win);return 0;
        }catch(Exception ex){
            Log("fatal",ex.HResult);
            if(test){File.WriteAllText(Path.Combine(args[1],"error.txt"),ex.ToString());return 1;}
            if(!system && (mode==""||mode=="--setup"))MessageBox.Show("無法啟動，請確認系統環境。錯誤碼 "+ex.HResult,"寬頻自動撥號");
            return 1;
        }
    }
}
sealed class Form {
    public Window Win;
    public T Get<T>(string name) where T:class{return (T)Win.FindName(name);}
    TextBox entry,user,visible;
    PasswordBox secret;
    CheckBox show,remember,auto,boot,retry;
    RadioButton create,existing;
    ComboBox choices;
    Button go,manage;
    TextBlock hint,status,passHint,userHint;
    List<Profile> items=new List<Profile>();
    string savedUser="";
    bool test,busy,masking;
    Options previous;
    Profile Selected {get{return choices.SelectedItem as Profile;}}
    bool IsNew {get{return create.IsChecked==true;}}
    string Password {get{return show.IsChecked==true?visible.Text:secret.Password;}}
    bool Retain {get{return remember.IsChecked==true;}}
    bool All {get{return boot.IsChecked==true;}}
    public Form(bool mock,bool setup){
        test=mock;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))Win=(Window)XamlReader.Load(stream);
        Win.Height=Math.Min(Win.Height,SystemParameters.WorkArea.Height);
        Win.Width=Math.Min(Win.Width,SystemParameters.WorkArea.Width);
        entry=Get<TextBox>("Entry");user=Get<TextBox>("User");visible=Get<TextBox>("VisibleSecret");
        secret=Get<PasswordBox>("Secret");show=Get<CheckBox>("ShowPass");remember=Get<CheckBox>("Remember");
        auto=Get<CheckBox>("Auto");boot=Get<CheckBox>("Boot");retry=Get<CheckBox>("Retry");
        create=Get<RadioButton>("New");existing=Get<RadioButton>("Existing");choices=Get<ComboBox>("Choices");
        hint=Get<TextBlock>("Hint");status=Get<TextBlock>("Status");go=Get<Button>("Go");manage=Get<Button>("Manage");
        passHint=Get<TextBlock>("PassHint");userHint=Get<TextBlock>("UserHint");Get<TextBlock>("Ver").Text="v"+Program.VERSION;
        show.Checked+=delegate{Mask(false);};show.Unchecked+=delegate{Mask(true);};
        user.TextChanged+=delegate{Hints();};secret.PasswordChanged+=delegate{Hints();};visible.TextChanged+=delegate{Hints();};
        remember.Checked+=delegate{Refresh();};remember.Unchecked+=delegate{Refresh();};
        auto.Checked+=delegate{Refresh();};auto.Unchecked+=delegate{Refresh();};
        boot.Checked+=delegate{Refresh();};boot.Unchecked+=delegate{Refresh();};
        boot.Click+=delegate{if(All&&!test&&!Options.Admin){boot.IsChecked=false;Elevate();}};
        create.Checked+=delegate{Mode();};existing.Checked+=delegate{Mode();};
        choices.SelectionChanged+=delegate{if(!IsNew)SelectEntry();};
        go.Click+=async delegate{await Submit();};
        manage.Click+=delegate{try{Menu();}catch(Exception ex){Error(ex);}};
        Win.Deactivated+=delegate{show.IsChecked=false;};
        if(!test){
            var watch=new DispatcherTimer{Interval=TimeSpan.FromSeconds(4)};
            watch.Tick+=delegate{
                if(busy||IsNew||Selected==null)return;
                if(status.Text!="已連線"&&status.Text!="尚未連線"&&status.Text!="連線處理中"&&!status.Text.StartsWith("已連線，"))return;
                try{int s=Ras.State(Selected);
                    if(s==0&&Options.Flag(Selected.Shared,"Paused"))Status("自動撥號已暫停，請檢查設定。",1);
                    else Status(s==1?"已連線":s==2?"連線處理中":"尚未連線",s==1?2:0);
                }catch(Exception e){Error(e);}
            };
            watch.Start();Win.Closed+=delegate{watch.Stop();};
        }
        Win.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){if(busy){e.Cancel=true;Status("正在處理，請等候撥號完成。",1);}};
        if(!test) {
            try{
                items=Ras.Profiles();
                var m=Options.Read(true);var u=Options.Read(false);
                previous=(m!=null&&m.Enabled)?m:(u??m);
            }catch(Exception ex){Error(ex);}
        }
        choices.ItemsSource=items;entry.Text=Suggest(items,"寬頻連線");
        if(previous!=null&&!setup){
            var found=items.FirstOrDefault(i=>i.Id==previous.Item.Id);
            if(found!=null){choices.SelectedItem=found;existing.IsChecked=true;}
        }
        if(setup){boot.IsChecked=true;Status("登入前模式會建立所有使用者可用的連線。",1);}
        Refresh();Hints();
    }
    public static string Suggest(List<Profile> list,string name){
        string result=name;int i=2;
        while(list.Any(p=>String.Equals(p.Name,result,StringComparison.OrdinalIgnoreCase)))result=name+" "+i++;
        return result;
    }
    void Mask(bool on){
        if(masking)return;masking=true;
        if(on){secret.Password=visible.Text;visible.Clear();}
        else{visible.Text=secret.Password;secret.Clear();}
        secret.Visibility=on?Visibility.Visible:Visibility.Collapsed;visible.Visibility=on?Visibility.Collapsed:Visibility.Visible;
        masking=false;Hints();
    }
    void Hints(){
        userHint.Visibility=user.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        passHint.Visibility=visible.Text.Length==0&&secret.SecurePassword.Length==0?Visibility.Visible:Visibility.Collapsed;
        passHint.Text=Retain&&savedUser!=""&&user.Text==savedUser?"已儲存，留空沿用原密碼":"輸入寬頻密碼";
    }
    void Refresh(){
        if(!Retain){auto.IsChecked=false;retry.IsChecked=false;}
        if(auto.IsChecked!=true)boot.IsChecked=false;
        auto.IsEnabled=retry.IsEnabled=Retain;boot.IsEnabled=Retain&&auto.IsChecked==true;
        hint.Text=!Retain?"單次連線，不儲存帳密或自動重撥":All?"共用連線，需系統管理員權限":"未勾選時，登入 Windows 後才撥號";
        go.Content=IsNew?"建立並連線":"套用並連線";
        Hints();
    }
    void Clear(){
        savedUser="";show.IsChecked=false;secret.Clear();visible.Clear();user.Clear();Hints();
    }
    void Mode(){
        Clear();entry.Visibility=IsNew?Visibility.Visible:Visibility.Collapsed;
        choices.Visibility=IsNew?Visibility.Collapsed:Visibility.Visible;
        if(!IsNew){
            if(items.Count==0){Status("尚無 PPPoE 連線，請選「新增連線」。",1);}
            else if(choices.SelectedIndex<0)choices.SelectedIndex=0;else SelectEntry();
        }else{Status("尚未連線",0);entry.Text=Suggest(items,"寬頻連線");}
        Refresh();
    }
    void SelectEntry(){
        var q=Selected;if(q==null)return;
        Clear();
        if(test)return;
        try{
            var opt=Options.Read(q.Shared);
            if(opt!=null&&opt.Item.Id==q.Id){
                remember.IsChecked=opt.Remember;auto.IsChecked=opt.Auto;retry.IsChecked=opt.Retry;
                boot.IsChecked=q.Shared&&opt.Auto;
            }else{boot.IsChecked=q.Shared&&auto.IsChecked==true;}
            if(Retain&&(!q.Shared||Options.Admin)){
                try{savedUser=Ras.SavedUser(q);user.Text=savedUser;}catch(Exception){savedUser="";}
            }
            int s=Ras.State(q);Status(s==1?"已連線":s==2?"連線處理中":"尚未連線",s==1?2:0);
            if(opt!=null&&opt.Item.Id==q.Id&&opt.Enabled&&Options.Flag(q.Shared,"Paused"))Status("自動撥號已暫停，請檢查設定後重新套用。",1);
        }catch(Exception ex){Error(ex);}
        Refresh();
    }
    void Status(string msg,int kind){
        var c=(SolidColorBrush)new BrushConverter().ConvertFromString(kind==2?"#098168":kind==1?"#AF471D":"#475E7D");
        status.Text=msg;status.ToolTip=msg;status.Foreground=c;
        Get<System.Windows.Shapes.Ellipse>("Dot").Fill=c;
    }
    void Error(Exception ex){
        var d=ex as DialError;Program.Log("operation_error",d==null?ex.HResult:d.Code);
        Status(d!=null||ex.GetType()==typeof(Exception)?ex.Message:"操作失敗，請檢查權限與服務。錯誤碼 "+ex.HResult,1);
    }
    bool Ask(string msg){return MessageBox.Show(Win,msg,"寬頻自動撥號",MessageBoxButton.YesNo,MessageBoxImage.None,MessageBoxResult.No)==MessageBoxResult.Yes;}
    void Elevate(){
        if(!Ask("登入前模式須以系統管理員身分開啟，所有使用者都能使用共用連線。重新開啟後需再輸入帳密。要繼續嗎？"))return;
        try{Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--setup"){UseShellExecute=true,Verb="runas"});Win.Close();}
        catch(System.ComponentModel.Win32Exception){Status("未取得授權，已保留原設定。",1);}
    }
    void Add(ContextMenu m,string title,Action fn){
        var mi=new MenuItem{Header=title,Padding=new Thickness(9,6,9,6)};
        mi.Click+=delegate{try{fn();}catch(Exception e){Error(e);}};m.Items.Add(mi);
    }
    void Menu(){
        if(test)return;
        var menu=new ContextMenu();
        foreach(bool a in new[]{false,true}){
            var opt=Options.Read(a);if(opt==null)continue;
            bool all=a;string prefix=a?"共用｜":"個人｜";
            if(a&&!Options.Admin){Add(menu,"以管理員身分管理共用設定",Elevate);continue;}
            if(opt.Remember)Add(menu,prefix+"忘記已儲存的帳密",delegate{
                if(!Ask("清除「"+opt.Item.Name+"」的"+(all?"共用":"個人")+"帳密並停用自動撥號？現有連線不會中斷。"))return;
                Options.Forget(opt);if(Selected!=null&&Selected.Id==opt.Item.Id){Clear();remember.IsChecked=false;}
                Status("已清除帳密並停用自動撥號。",0);
            });
            if(opt.Enabled){
                Add(menu,prefix+"暫停自動撥號",delegate{Options.Pause(all,true);Status("已暫停。按「套用並連線」可恢復。",0);});
                Add(menu,prefix+"停用自動啟動與重撥",delegate{Options.Stop(all);auto.IsChecked=retry.IsChecked=false;Status("已停用自動啟動與重撥。",0);});
            }
        }
        Add(menu,"重新整理連線清單",delegate{items=Ras.Profiles();choices.ItemsSource=items;create.IsChecked=true;Mode();});
        Add(menu,"開啟記錄資料夾",delegate{Process.Start("explorer.exe","\""+Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"YangMieh.PPPoEDialer","logs")+"\"");});
        manage.ContextMenu=menu;menu.PlacementTarget=manage;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;menu.IsOpen=true;
    }
    public static void Validate(string name,string account,string password,bool reuse){
        if(String.IsNullOrWhiteSpace(name)||name.Length>256||name.IndexOfAny(new[]{'\r','\n','\0'})>=0)throw new Exception("請輸入有效的連線名稱");
        if(String.IsNullOrWhiteSpace(account)||account.Length>256)throw new Exception("請輸入寬頻帳號");
        if(!reuse&&String.IsNullOrEmpty(password))throw new Exception("請輸入寬頻密碼");
    }
    public async Task Submit(){
        if(busy)return;
        var p=IsNew?null:Selected;bool add=p==null;
        bool keep=Retain;bool shared=All||(p!=null&&p.Shared);
        string account=user.Text.Trim(),pass=Password;
        string name=IsNew?entry.Text.Trim():(p==null?"":p.Name);
        bool reuse=!IsNew&&keep&&savedUser!=""&&savedUser==account&&pass=="";
        try{
            Validate(name,account,pass,reuse);
            if(test){Status("模擬連線完成",2);return;}
            if(!IsNew&&p==null)throw new Exception("請選擇連線");
            if(add&&items.Any(i=>String.Equals(i.Name,name,StringComparison.OrdinalIgnoreCase)))throw new Exception("名稱已使用，請修改名稱或選用現有連線");
            var other=Options.Read(!shared);
            if((shared||other!=null&&other.Enabled&&other.Machine)&&!Options.Admin){Elevate();return;}
            if(All&&p!=null&&!p.Shared)throw new Exception("請在「新增連線」建立共用連線，原連線會保留。");
            if(!All&&p!=null&&p.Shared&&(auto.IsChecked==true||retry.IsChecked==true))throw new Exception("登入後模式請新增個人連線，或勾選登入前連線。");
            if(shared&&!Ask("這是共用連線，所有使用者都可以使用。確定要套用設定嗎？"))return;
            if(!add&&!reuse&&keep&&!Ask("連線成功後，將以本次輸入的帳密更新這條連線。確定繼續嗎？"))return;
            if(!keep&&!add&&!Ask("這次僅手動撥號。成功後會清除這條連線已儲存的帳密並停用本工具的自動撥號，確定繼續嗎？"))return;
            if(other!=null&&other.Enabled&&!Ask("新設定會停用原本的自動撥號排程。確定切換嗎？"))return;
            var o=new Options{Remember=keep,Auto=auto.IsChecked==true,Retry=retry.IsChecked==true};
            busy=true;((UIElement)Win.Content).IsEnabled=false;show.IsChecked=false;
            Status(add?"正在建立 PPPoE 連線…":"正在檢查連線…",0);
            if(add){
                p=await Task.Run(()=>Ras.Create(name,shared));
                items.Add(p);choices.Items.Refresh();choices.SelectedItem=p;
                existing.IsChecked=true;user.Text=account;remember.IsChecked=keep;
                auto.IsChecked=o.Auto;retry.IsChecked=o.Retry;boot.IsChecked=shared&&o.Auto;
            }
            o.Item=p;Status("正在連線，請稍候…",0);
            await Task.Run(delegate{
                Ras.Verify(p);
                int current=Ras.State(p);
                if(current==2)throw new Exception("正在撥號，請稍後再試");
                if(current==1&&keep&&!reuse)throw new Exception("目前已連線。若要更換帳密，請先中斷此連線。");
                if(current==0)Ras.Dial(p,account,reuse?null:pass);
                if(keep&&!reuse)Ras.Save(p,account,pass,false);
                if(!keep&&!add)Ras.Save(p,null,null,true);
                try{o.Apply();}catch(Exception e){
                    Program.Log("schedule_error",e.HResult);
                    throw new Exception("已連線，但未能套用排程。請檢查權限，錯誤碼 "+e.HResult);
                }
            });
            Program.Log("apply_ok",0);previous=o;
            Clear();if(keep){savedUser=account;user.Text=account;}
            Status(keep?"已連線，設定已套用。":"已連線，本次未儲存帳密。",2);
        }catch(Exception e){
            if(!test&&keep&&p!=null&&busy){
                try{savedUser=Ras.SavedUser(p);Hints();}catch{}
            }
            Error(e);
        }
        finally{pass=null;busy=false;((UIElement)Win.Content).IsEnabled=true;}
    }
}