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
    public const string VERSION="1.0.5";
    static string logfile;
    public static void Log(string what,int code){
        try{lock(typeof(Program))File.AppendAllText(logfile,"{\"time\":\""+DateTime.Now.ToString("o")+"\",\"version\":\""+VERSION+"\",\"event\":\""+what+"\",\"code\":"+code+"}\r\n",Encoding.UTF8);}catch{}
    }
    internal static void StartLog(string folder){
        Directory.CreateDirectory(folder);
        logfile=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd-HHmmssfff")+"-"+Process.GetCurrentProcess().Id+".jsonl");
        Log("start",0);
    }
    [STAThread] public static int Main(string[] args){
        string mode=args.FirstOrDefault()??"";
        bool system=WindowsIdentity.GetCurrent().IsSystem;
        bool background=mode=="--boot"||mode=="--login";
        if((mode!=""&&!background)||system!=(mode=="--boot"))return 2;
        if(!system&&!Options.Admin){
            if(!background)MessageBox.Show("請以系統管理員身分開啟。","寬頻自動撥號");
            return 5;
        }
        try{
            StartLog(Path.Combine(Environment.GetFolderPath(system?Environment.SpecialFolder.ProgramFiles:Environment.SpecialFolder.LocalApplicationData),"YangMieh.PPPoEDialer","logs"));
            Log(system?"system_start":"admin_start",background?1:0);
            if(system){Worker.Run(true);return 0;}
            bool login=mode=="--login";
            if(login){
                var o=Options.Read(false);
                var shared=Options.Read(true);
                if(o==null||!o.Enabled||(shared!=null&&shared.Enabled)){
                    Log("login_inactive",0);return 0;
                }
            }
            var app=new Application();
            System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall=false;
            using(var instance=new DesktopInstance()){
                if(!instance.First){instance.Signal(login);return 0;}
                var f=new Form(false,login);
                f.AttachTray(login);
                app.SessionEnding+=delegate{f.SessionEnding();};
                instance.Listen(f);
                app.Run(f.Win);
            }
            return 0;
        }catch(Exception ex){
            Log("fatal",ex.HResult);
            if(!system)MessageBox.Show("無法啟動，請確認系統環境。錯誤碼 "+ex.HResult,"寬頻自動撥號");
            return 1;
        }
    }
}
sealed partial class Form {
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
    bool loaded,editing,dirty;
    Options automaticClick;
    internal Func<Profile,DialCredentials> ReadSaved=p=>CredentialStore.For(p).Required(p);
    internal Func<Profile,string,string,bool,Task> ConnectAsync=(p,u,s,change)=>Task.Run(()=>Connect(p,u,s,change));
    void Changed(){
        if(!masking&&!editing){dirty=true;loaded=false;}
        Hints();
    }
    void Fill(DialCredentials data){
        editing=true;
        try{
            show.IsChecked=false;user.Text=data.Account;secret.Password=data.Password;
            loaded=true;dirty=false;
        }finally{editing=false;}
    }
    bool test,busy,masking,openingForLogin;
    Options previous;
    Profile Selected {get{return choices.SelectedItem as Profile;}}
    bool IsNew {get{return create.IsChecked==true;}}
    string Password {get{return show.IsChecked==true?visible.Text:secret.Password;}}
    bool Retain {get{return remember.IsChecked==true;}}
    bool All {get{return boot.IsChecked==true;}}
    public Form(bool mock,bool scheduled=false){
        openingForLogin=scheduled;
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
        user.TextChanged+=delegate{Changed();};secret.PasswordChanged+=delegate{Changed();};visible.TextChanged+=delegate{Changed();};
        remember.Checked+=delegate{Refresh();};remember.Unchecked+=delegate{Refresh();};
        auto.Checked+=delegate{Refresh();};auto.Unchecked+=delegate{Refresh();};
        boot.Checked+=delegate{Refresh();};boot.Unchecked+=delegate{Refresh();};
        create.Checked+=delegate{Mode();};existing.Checked+=delegate{Mode();};
        choices.SelectionChanged+=delegate{if(!IsNew)SelectEntry();};
        go.Click+=async delegate{
            var startup=automaticClick;automaticClick=null;
            await Submit(startup);
        };
        manage.Click+=delegate{try{Menu();}catch(Exception ex){Error(ex);}};
        Win.Deactivated+=delegate{show.IsChecked=false;};
        if(!test) {
            try{
                items=Ras.Profiles();
                var m=Options.Read(true);var u=Options.Read(false);
                previous=(m!=null&&m.Enabled)?m:(u??m);
            }catch(Exception ex){Error(ex);}
        }
        choices.ItemsSource=items;entry.Text=Suggest(items,"寬頻連線");
        if(previous!=null){
            var found=items.FirstOrDefault(i=>i.Id==previous.Item.Id&&i.Shared==previous.Machine);
            if(found!=null){choices.SelectedItem=found;existing.IsChecked=true;}
        }
        openingForLogin=false;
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
        passHint.Text="輸入寬頻密碼";
    }
    void Refresh(){
        if(!Retain){auto.IsChecked=false;retry.IsChecked=false;}
        if(auto.IsChecked!=true)boot.IsChecked=false;
        auto.IsEnabled=retry.IsEnabled=Retain;boot.IsEnabled=Retain&&auto.IsChecked==true;
        hint.Text=!Retain?"單次連線，不儲存帳密或自動重撥":auto.IsChecked!=true?"已關閉開機自動撥號":All?"開機時撥號，所有使用者都能使用此連線":"登入後載入帳密，立即套用並連線";
        go.Content=IsNew?"建立並連線":"套用並連線";
        Hints();
    }
    void Clear(){
        show.IsChecked=false;secret.Clear();visible.Clear();user.Clear();loaded=dirty=false;Hints();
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
            bool remembered=opt!=null&&opt.Item.Id==q.Id&&opt.Remember;
            // During automatic startup load once, immediately before the Click event.
            if(remembered&&openingForLogin&&opt.Auto&&!q.Shared&&!Options.Flag(false,"Paused")){
                Refresh();return;
            }
            if(remembered){
                try{Fill(ReadSaved(q));}
                catch(Exception){
                    try{user.Text=Ras.SavedUser(q);}catch(Exception){}
                    dirty=false;loaded=false;
                    Status("請重新輸入寬頻帳密，並套用新版設定。",1);
                    Refresh();return;
                }
            }
            int s=Ras.State(q);Status(s==1?"已連線":s==2?"連線處理中":"尚未連線",s==1?2:0);
            if(opt!=null&&opt.Item.Id==q.Id&&opt.Enabled&&Options.Flag(q.Shared,"Paused"))Status("自動撥號已暫停，請檢查設定後重新套用。",1);
        }catch(Exception ex){Error(ex);}
        Refresh();
    }
    void Status(string msg,int kind){
        var c=(SolidColorBrush)new BrushConverter().ConvertFromString(kind==2?"#098168":kind==1?"#AF471D":kind==3?"#155BB9":"#475E7D");
        status.Text=msg;status.ToolTip=msg;status.Foreground=c;
        Get<System.Windows.Shapes.Ellipse>("Dot").Fill=c;
    }
    void Error(Exception ex){
        var d=ex as DialError;Program.Log("operation_error",d==null?ex.HResult:d.Code);
        Status(d!=null||ex.GetType()==typeof(Exception)?ex.Message:"操作失敗，請檢查權限與服務。錯誤碼 "+ex.HResult,1);
    }
    bool Ask(string msg){return MessageBox.Show(Win,msg,"寬頻自動撥號",MessageBoxButton.YesNo,MessageBoxImage.None,MessageBoxResult.No)==MessageBoxResult.Yes;}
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
            if(opt.Remember)Add(menu,prefix+"忘記已儲存的帳密",delegate{
                if(!Ask("清除「"+opt.Item.Name+"」的"+(all?"共用":"個人")+"帳密並停用自動撥號？現有連線不會中斷。"))return;
                Options.Forget(opt);StopWatching(all);if(Selected!=null&&Selected.Id==opt.Item.Id){Clear();remember.IsChecked=false;}
                Status("已清除帳密並停用自動撥號。",0);
            });
            if(opt.Enabled){
                Add(menu,prefix+"暫停自動撥號",delegate{Options.Pause(all,true);StopWatching(all);Status("已暫停。按「套用並連線」可恢復。",0);});
                Add(menu,prefix+"停用自動啟動與重撥",delegate{Options.Stop(all);StopWatching(all);auto.IsChecked=retry.IsChecked=false;Status("已停用自動啟動與重撥。",0);});
            }
        }
        Add(menu,"重新整理連線清單",delegate{items=Ras.Profiles();choices.ItemsSource=items;create.IsChecked=true;Mode();});
        Add(menu,"開啟記錄資料夾",delegate{Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"YangMieh.PPPoEDialer","logs")+"\"");});
        manage.ContextMenu=menu;menu.PlacementTarget=manage;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;menu.IsOpen=true;
    }
    public static void Validate(string name,string account,string password){
        if(String.IsNullOrWhiteSpace(name)||name.Length>256||name.IndexOfAny(new[]{'\r','\n','\0'})>=0)throw new Exception("請輸入有效的連線名稱");
        if(String.IsNullOrWhiteSpace(account)||account.Length>256)throw new Exception("請輸入寬頻帳號");
        if(String.IsNullOrEmpty(password)||password.Length>256)throw new Exception("請輸入寬頻密碼");
    }
    // Manual and login attempts share the same RAS checks, without re-saving settings on login.
    static void Connect(Profile p,string account,string pass,bool changingCredentials){
        Ras.Verify(p);
        int current=Ras.State(p);
        if(current==2)throw new DialError(600,"正在撥號，請稍後再試");
        if(current==1&&changingCredentials)throw new Exception("目前已連線。若要更換帳密，請先中斷此連線。");
        if(current==0)Ras.Dial(p,account,pass);
    }
    public async Task Submit(Options startup=null){
        if(busy||exiting||submitting)return;
        bool automatic=startup!=null;
        if(!automatic)CancelInitial();
        submitting=true;
        var p=IsNew?null:Selected;bool add=p==null;
        bool keep=Retain;bool shared=All||(p!=null&&p.Shared);
        string account=user.Text.Trim(),pass=Password;
        string name=IsNew?entry.Text.Trim():(p==null?"":p.Name);
        bool changed=!loaded||dirty;
        try{
            Validate(name,account,pass);
            if(test&&!automatic){Status("模擬連線完成",2);return;}
            if(!IsNew&&p==null)throw new Exception("請選擇連線");
            if(add&&items.Any(i=>String.Equals(i.Name,name,StringComparison.OrdinalIgnoreCase)))throw new Exception("名稱已使用，請修改名稱或選用現有連線");
            if(!test&&!shared&&!Options.SameDesktopAccount()){
                Program.Log("different_desktop_account",1);
                throw new Exception("請用登入中的管理員帳戶設定個人連線，或改用登入前共用連線。");
            }
            var other=test?null:Options.Read(!shared);
            if(automatic){
                if(shared||add||!keep||changed||!startup.Auto||!startup.Enabled||p.Id!=startup.Item.Id||
                   auto.IsChecked!=true||retry.IsChecked!=startup.Retry||!Active()||(other!=null&&other.Enabled))
                    throw new Exception("設定已變更，請確認後再套用。");
                Program.Log("login_submit",0);
            }
            if(All&&p!=null&&!p.Shared)throw new Exception("請在「新增連線」建立共用連線，原連線會保留。");
            if(!All&&p!=null&&p.Shared&&(auto.IsChecked==true||retry.IsChecked==true))throw new Exception("登入後模式請新增個人連線，或勾選登入前連線。");
            if(shared&&!Ask("這是共用連線，所有使用者都可以使用。確定要套用設定嗎？"))return;
            if(!add&&changed&&keep&&!Ask("連線成功後，將以本次輸入的帳密更新這條連線。確定繼續嗎？"))return;
            if(!keep&&!add&&!Ask("這次僅手動撥號。成功後會清除這條連線已儲存的帳密並停用本工具的自動撥號，確定繼續嗎？"))return;
            if(other!=null&&other.Enabled&&!Ask("新設定會停用原本的自動撥號排程。確定切換嗎？"))return;
            var o=startup??new Options{Remember=keep,Auto=auto.IsChecked==true,Retry=retry.IsChecked==true};
            SetBusy(true);
            Status(add?"正在建立 PPPoE 連線…":"正在檢查連線…",0);
            if(add){
                p=await Task.Run(()=>Ras.Create(name,shared));
                items.Add(p);choices.Items.Refresh();choices.SelectedItem=p;
                existing.IsChecked=true;user.Text=account;secret.Password=pass;remember.IsChecked=keep;
                auto.IsChecked=o.Auto;retry.IsChecked=o.Retry;boot.IsChecked=shared&&o.Auto;
            }
            if(!automatic)o.Item=p;
            Status("正在連線，請稍候…",0);
            Program.Log(automatic?"worker_dial":"manual_dial",0);
            await ConnectAsync(p,account,pass,keep&&changed);
            if(automatic){
                // Same Click and dial path, but the scheduled settings are already applied.
                Program.Log("connected",0);monitor=o.Retry;due=0;
                Status("已連線",2);Connected(true);return;
            }
            await Task.Run(delegate{
                try{
                    var store=CredentialStore.For(p);
                    if(keep)store.Save(p,new DialCredentials(account,pass));
                    else if(!add)Options.ClearCredentials(p);
                }catch(Exception e){
                    Program.Log("credentials_write_error",e.HResult);
                    throw new Exception("已連線，帳密設定未完成。請檢查儲存權限並重新套用。");
                }
                try{o.Apply();}catch(Exception e){
                    Program.Log("schedule_error",e.HResult);
                    throw new Exception("已連線，自動設定未完成。錯誤碼 0x"+e.HResult.ToString("X8"));
                }
            });
            Program.Log("apply_ok",0);previous=o;
            Watch(o,false,true);
            Clear();if(keep)Fill(new DialCredentials(account,pass));
            Status(keep?"已連線，設定已套用。":"已連線，本次未儲存帳密。",2);
            Connected(true);
        }catch(Exception e){
            if(automatic){if(tray!=null)tray.Update(0);Failure(e);}
            else Error(e);
        }
        finally{pass=null;submitting=false;SetBusy(false);}
    }
}