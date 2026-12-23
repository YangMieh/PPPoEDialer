using System;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Reflection;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;

sealed partial class Form {
    const string Green="#098168",Blue="#155BB9",Red="#AF471D",Gray="#475E7D",Muted="#617694";
    const string BootSuffix="（開機）",PersonalSuffix="（個人）";
    public Window Win;
    public T Get<T>(string name) where T:class{return (T)Win.FindName(name);}
    readonly Backend sys;
    readonly TextBox user,visible;
    readonly PasswordBox secret;
    readonly CheckBox show,remember,auto,retry;
    readonly Button go,change,advanced;
    readonly TextBlock title,sub,note,hint,last,passHint,userHint;
    readonly StackPanel inputs,automation;
    List<Profile> items=new List<Profile>();
    Profile chosen;                 // null: create a new connection when submitting
    Options previous,automaticClick;
    bool before=true;               // connect before Windows sign-in
    bool paused,resumeAuto=true,resumeRetry=true;
    bool loaded,editing,dirty,masking,busy,denied,openPopup;
    Popup popup;
    string Password {get{return show.IsChecked==true?visible.Text:secret.Password;}}
    bool Retain {get{return remember.IsChecked==true;}}

    public Form(Backend backend,bool scheduled=false){
        sys=backend;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))Win=(Window)XamlReader.Load(stream);
        Win.MaxHeight=SystemParameters.WorkArea.Height;
        Win.Width=Math.Min(Win.Width,SystemParameters.WorkArea.Width);
        user=Get<TextBox>("User");visible=Get<TextBox>("VisibleSecret");secret=Get<PasswordBox>("Secret");
        show=Get<CheckBox>("ShowPass");remember=Get<CheckBox>("Remember");auto=Get<CheckBox>("Auto");retry=Get<CheckBox>("Retry");
        go=Get<Button>("Go");change=Get<Button>("Change");advanced=Get<Button>("Advanced");
        title=Get<TextBlock>("Title");sub=Get<TextBlock>("Sub");note=Get<TextBlock>("Note");hint=Get<TextBlock>("Hint");last=Get<TextBlock>("Last");
        passHint=Get<TextBlock>("PassHint");userHint=Get<TextBlock>("UserHint");inputs=Get<StackPanel>("Inputs");automation=Get<StackPanel>("Automation");
        Get<TextBlock>("Ver").Text="PPPoE   /   Windows   /   v"+Program.VERSION;
        show.Checked+=delegate{Mask(false);};show.Unchecked+=delegate{Mask(true);};
        user.TextChanged+=delegate{Changed();};secret.PasswordChanged+=delegate{Changed();};visible.TextChanged+=delegate{Changed();};
        foreach(var box in new[]{remember,auto,retry})box.Click+=delegate(object sender,RoutedEventArgs e){
            if(sender!=remember)paused=false; // An explicit choice replaces the one kept for resuming.
            Refresh();
        };
        go.Click+=async delegate{
            var startup=automaticClick;automaticClick=null;
            if(startup==null&&(busy||AutoDialing))await StopNow();else await Submit(startup);
        };
        change.Click+=delegate{Open(change,BuildPicker(),PlacementMode.Bottom);};
        advanced.Click+=delegate{Open(advanced,BuildAdvanced(),PlacementMode.Top);};
        Win.Deactivated+=delegate{show.IsChecked=false;};
        try{Load();}catch(Exception ex){Error(ex);}
        Refresh();
        if(shown.Length==0)Observe(true);
    }
    // ---- Choosing the connection
    void Load(){
        items=sys.Profiles();
        var machine=sys.Read(true);var personal=sys.Read(false);
        previous=machine!=null&&machine.Enabled?machine:(personal??machine);
        if(previous!=null){
            remember.IsChecked=previous.Remember;auto.IsChecked=previous.Auto;retry.IsChecked=previous.Retry;
            if(previous.Enabled)before=previous.Machine;
            if(!previous.Remember){remember.IsChecked=auto.IsChecked=retry.IsChecked=true;} // Fresh choice after forgetting.
            paused=previous.Enabled&&sys.Paused(previous.Machine);
            if(paused){resumeAuto=previous.Auto;resumeRetry=previous.Retry;auto.IsChecked=retry.IsChecked=false;}
        }
        Profile best=previous==null?null:items.FirstOrDefault(i=>i.Id==previous.Item.Id&&i.Shared==previous.Machine);
        if(best==null){
            var online=sys.Online();
            if(online!=null)best=items.FirstOrDefault(i=>online.Id!=Guid.Empty?i.Id==online.Id:i.Name==online.Name);
        }
        if(best==null)best=items.FirstOrDefault(i=>sys.Account(i).Length>0);
        Choose(best??items.FirstOrDefault());
    }
    void Choose(Profile p){
        chosen=p;denied=false;Clear();
        if(p==null)return;
        if(previous!=null&&previous.Remember&&previous.Item.Id==p.Id){
            try{Fill(sys.Saved(p));return;}
            catch(Exception){}
        }
        string name=AccountOf(p);
        if(name.Length==0)return;
        editing=true;try{user.Text=name;}finally{editing=false;}
        Hints();
    }
    string AccountOf(Profile p){
        if(previous!=null&&previous.Remember&&previous.Item.Id==p.Id)try{return sys.Saved(p).Account;}catch(Exception){}
        try{return sys.Account(p);}catch(Exception e){Program.Log("account_error",e.HResult);return "";}
    }
    public static string Suggest(List<Profile> list,string name){
        string result=name;int i=2;
        while(list.Any(p=>String.Equals(p.Name,result,StringComparison.OrdinalIgnoreCase)))result=name+" "+i++;
        return result;
    }
    // Before sign-in Windows can only use an all-users entry, so a counterpart may be needed.
    // The original connection is kept.
    Profile Resolve(Profile p,bool shared){
        if(p==null)return sys.Create(Suggest(items,"寬頻連線"),shared);
        if(p.Shared==shared)return p;
        string stem=p.Name;
        foreach(var tail in new[]{BootSuffix,PersonalSuffix})if(stem.EndsWith(tail)&&stem.Length>tail.Length)stem=stem.Substring(0,stem.Length-tail.Length);
        string name=stem+(shared?BootSuffix:PersonalSuffix);
        var twin=items.FirstOrDefault(i=>i.Shared==shared&&(i.Name==name||i.Name==stem));
        return twin??sys.Create(Suggest(items,name),shared);
    }
    // ---- Fields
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
        Hints();
    }
    void Clear(){
        editing=true;
        try{show.IsChecked=false;secret.Clear();visible.Clear();user.Clear();loaded=dirty=false;}finally{editing=false;}
        Hints();
    }
    void Mask(bool on){
        if(masking)return;masking=true;
        if(on){secret.Password=visible.Text;visible.Clear();}
        else{visible.Text=secret.Password;secret.Clear();}
        secret.Visibility=on?Visibility.Visible:Visibility.Collapsed;visible.Visibility=on?Visibility.Collapsed:Visibility.Visible;
        masking=false;Hints();
    }
    static Visibility Seen(bool on){return on?Visibility.Visible:Visibility.Collapsed;}
    static Brush Paint(string color){return (Brush)new BrushConverter().ConvertFromString(color);}
    void Hints(){
        userHint.Visibility=Seen(user.Text.Length==0);
        passHint.Visibility=Seen(visible.Text.Length==0&&secret.SecurePassword.Length==0);
        note.Visibility=Seen(line==1&&!loaded&&!busy);
    }
    void Refresh(){
        if(!Retain){auto.IsChecked=retry.IsChecked=false;}
        auto.IsEnabled=retry.IsEnabled=Retain;
        bool stop=busy||AutoDialing;
        go.Content=stop?"停止連線":line==1?"儲存設定":!Retain?"連線":denied?"重新連線":"連線並儲存";
        hint.Text=!Retain?"未記住帳號密碼，無法自動撥號":
            paused?(line==1?"目前已關閉，按「儲存設定」後會恢復勾選":"已中斷連線，按「連線並儲存」後會恢復勾選"):
            auto.IsChecked!=true?"已關閉，開機後不會自動連線":
            before?"開機後在背景自動連線，不用登入 Windows":"登入 Windows 後自動開啟程式並連線";
        go.Background=Paint(stop?"#FFFFFF":"#205EDA");go.BorderBrush=Paint(stop?"#CAD7E7":"#205EDA");go.Foreground=Paint(stop?"#28456B":"#FFFFFF");
        inputs.IsEnabled=automation.IsEnabled=change.IsEnabled=!stop;
        inputs.Opacity=automation.Opacity=stop?.85:1;
        advanced.IsEnabled=!busy;
        secret.BorderBrush=visible.BorderBrush=Paint(denied?Red:"#C9D5E5");
        Hints();
    }
    void View(string head,string text,string color){
        shown=head;title.Text=head;sub.Text=text;sub.Visibility=Seen(text.Length>0);
        title.Foreground=Paint(color);Get<System.Windows.Shapes.Ellipse>("Dot").Fill=title.Foreground;
    }
    static string Reason(int code){return code<0?"無法讀取設定或帳密":DialError.Explain(code);}
    void Error(Exception ex){
        var d=ex as DialError;int code=d==null?ex.HResult:d.Code;
        Program.Log("operation_error",code);
        denied=d!=null&&DialError.Denied(code);
        if(denied)View("帳號或密碼不正確","請確認後重新輸入（"+code+"）",Red);
        else if(d!=null)View("無法連線",DialError.Explain(code)+"（"+code+"）",Red);
        else View("尚未完成",ex.GetType()==typeof(Exception)?ex.Message:"請檢查權限與服務。錯誤碼 0x"+ex.HResult.ToString("X8"),Red);
        Refresh();
    }
    bool Ask(string msg){return MessageBox.Show(Win,msg,"寬頻自動撥號",MessageBoxButton.YesNo,MessageBoxImage.None,MessageBoxResult.No)==MessageBoxResult.Yes;}
    internal Func<string,bool> Confirm;
    // ---- Popups
    void Open(FrameworkElement target,FrameworkElement body,PlacementMode place){
        if(openPopup)return;
        popup=new Popup{PlacementTarget=target,Placement=place,StaysOpen=false,AllowsTransparency=true,PopupAnimation=PopupAnimation.Fade,
            Child=new Border{Padding=new Thickness(12),Child=body}};
        // Leave room for the shadow, and line the picker up with the right edge of its button.
        popup.HorizontalOffset=place==PlacementMode.Top?-12:target.ActualWidth-body.Width-4;
        popup.VerticalOffset=place==PlacementMode.Top?6:-6;
        popup.Closed+=delegate{Win.Dispatcher.BeginInvoke(new Action(delegate{openPopup=false;}));};
        openPopup=popup.IsOpen=true;
    }
    void ClosePopup(){if(popup!=null)popup.IsOpen=false;}
    static TextBlock Line1(string text,bool bold,string color){return new TextBlock{Text=text,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,Foreground=Paint(color),TextTrimming=TextTrimming.CharacterEllipsis};}
    static TextBlock Line2(string text,string color){return new TextBlock{Text=text,FontSize=12,Foreground=Paint(color),Margin=new Thickness(0,2,0,0),TextTrimming=TextTrimming.CharacterEllipsis};}
    static Border Rule(){return new Border{Background=Paint("#E6EDF6"),Height=1,Margin=new Thickness(6,4,6,4)};}
    Border Shell(double width,StackPanel body){
        // A popup is outside the window's tree and does not inherit its font.
        var shell=new Border{Style=(Style)Win.FindResource("popup"),Width=width,Child=body,UseLayoutRounding=true};
        TextBlock.SetFontFamily(shell,Win.FontFamily);TextBlock.SetFontSize(shell,Win.FontSize);TextBlock.SetForeground(shell,Win.Foreground);
        TextOptions.SetTextFormattingMode(shell,TextFormattingMode.Display);
        return shell;
    }
    Button Row(StackPanel body,string name,Action click,params UIElement[] parts){
        var stack=new StackPanel();foreach(var part in parts)stack.Children.Add(part);
        var b=new Button{Name=name,Style=(Style)Win.FindResource("row"),Content=stack,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        b.Click+=delegate{ClosePopup();try{click();}catch(Exception e){Error(e);}};
        body.Children.Add(b);return b;
    }
    internal FrameworkElement BuildPicker(){
        var body=new StackPanel();
        try{items=sys.Profiles();}catch(Exception e){Program.Log("list_error",e.HResult);}
        Profile online=null;try{online=sys.Online();}catch(Exception e){Program.Log("list_error",e.HResult);}
        foreach(var entry in items){
            var p=entry;string name=AccountOf(p);
            bool on=online!=null&&(online.Id!=Guid.Empty?online.Id==p.Id:online.Name==p.Name);
            bool current=chosen!=null&&chosen.Id==p.Id;
            var row=Row(body,"Pick",delegate{Choose(p);Observe(true);},Line1(p.Name,current,"#182E4D"),
                Line2((name.Length>0?"帳號 "+name:"未存帳號")+" · "+(on?"已連線":"未連線"),on?Green:Muted));
            if(current)row.Background=Paint("#EAF1FD");
        }
        if(items.Count==0)body.Children.Add(new TextBlock{Text="電腦裡還沒有寬頻連線",FontSize=12,Foreground=Paint(Muted),Margin=new Thickness(12,8,12,8)});
        body.Children.Add(Rule());
        Row(body,"PickNew",delegate{Choose(null);Observe(true);user.Focus();},Line1(items.Count==0?"＋ 建立連線":"＋ 建立另一條連線",false,"#205CCA"));
        return Shell(300,body);
    }
    internal FrameworkElement BuildAdvanced(){
        var body=new StackPanel();
        var boot=new CheckBox{Name="Boot",Style=(Style)Win.FindResource(typeof(CheckBox)),Content="登入 Windows 前就連線",IsChecked=before,IsEnabled=!AutoDialing};
        // Not Click: assistive tools toggle the box without raising it.
        RoutedEventHandler changed=delegate{
            before=boot.IsChecked==true;Refresh();
            View(title.Text,"設定已變更，按「"+go.Content+"」後生效",line==1?Green:Gray);
        };
        boot.Checked+=changed;boot.Unchecked+=changed;
        var top=new StackPanel{Margin=new Thickness(12,9,12,9)};
        top.Children.Add(boot);
        top.Children.Add(new TextBlock{Text="所有使用者共用，在背景撥號、不顯示視窗",FontSize=12,Foreground=Paint(Muted),Margin=new Thickness(25,4,0,0)});
        body.Children.Add(top);body.Children.Add(Rule());
        Row(body,"Disconnect",async delegate{await Disconnect();},Line1("中斷連線",false,"#182E4D"),Line2("同時關閉開機自動撥號與斷線重撥",Muted))
            .IsEnabled=line!=0||(previous!=null&&previous.Enabled&&!paused);
        Row(body,"Logs",OpenLogs,Line1("開啟記錄資料夾",false,"#182E4D"));
        Row(body,"Forget",ForgetSaved,Line1("忘記已儲存的帳密",false,Red)).IsEnabled=previous!=null&&previous.Remember&&!AutoDialing;
        return Shell(292,body);
    }
    void OpenLogs(){
        bool machine=previous!=null&&previous.Enabled&&previous.Machine;
        string folder=Path.Combine(Environment.GetFolderPath(machine?Environment.SpecialFolder.ProgramFiles:Environment.SpecialFolder.LocalApplicationData),"YangMieh.PPPoEDialer","logs");
        Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+folder+"\"");
    }
    void ForgetSaved(){
        if(!Confirm("清除「"+previous.Item.Name+"」已儲存的帳密，並停用自動撥號？\n目前的連線不會中斷。"))return;
        sys.Forget(previous);StopWatching();
        previous=sys.Read(previous.Machine);paused=false;Clear();
        auto.IsChecked=retry.IsChecked=false;
        Observe(true);View(title.Text,"已清除帳密並停用自動撥號",line==1?Green:Gray);
    }
    // ---- Actions
    public static void Validate(string account,string password){
        if(String.IsNullOrWhiteSpace(account)||account.Length>256)throw new Exception("請輸入寬頻帳號");
        if(String.IsNullOrEmpty(password)||password.Length>256)throw new Exception("請輸入寬頻密碼");
    }
    public async Task Submit(Options startup=null){
        if(busy||exiting)return;
        bool automatic=startup!=null,resuming=paused;
        string account=user.Text.Trim(),pass=Password;
        bool keep=Retain,changed=!loaded||dirty;
        var p=chosen;
        var o=startup??new Options{Remember=keep,Auto=keep&&(resuming?resumeAuto:auto.IsChecked==true),Retry=keep&&(resuming?resumeRetry:retry.IsChecked==true)};
        bool automated=o.Auto||o.Retry;
        // Without automation there is no reason to convert an existing entry.
        bool shared=automated||p==null?keep&&before:p.Shared;
        bool hide=false;
        try{
            Validate(account,pass);
            if(automatic){
                if(p==null||p.Id!=startup.Item.Id||p.Shared||changed||!keep||!Active())throw new Exception("設定已變更，請確認後再連線");
                Program.Log("login_submit",0);
            }else{
                if(automated&&!shared&&!sys.SameUser()){
                    Program.Log("different_desktop_account",1);
                    throw new Exception("目前登入的不是這個管理員帳戶，請在「進階」勾選「登入 Windows 前就連線」");
                }
                if(!keep&&p!=null&&!Confirm("這次只會手動連線，並清除這條連線已儲存的帳密、停用自動撥號。確定繼續嗎？"))return;
                StopWatching();
            }
            stopping=denied=false;
            line=await Task.Run(()=>sys.Line());
            if(line==2)throw new DialError(600,"正在撥號");
            bool dial=line==0;
            SetBusy(true);
            if(dial)View("正在連線","請稍候",Blue);
            if(!automatic){
                var target=await Task.Run(()=>Resolve(p,shared));
                chosen=o.Item=target;
                if(!items.Any(i=>i.Id==target.Id))items.Add(target);
            }
            if(dial){
                if(automatic){live.Dialing();sys.Record(live);}
                Program.Log(automatic?"worker_dial":"manual_dial",automatic?live.Attempt:0);
                var item=chosen;
                await Task.Run(()=>sys.Dial(item,account,pass));
                Program.Log("connected",0);line=1;
            }
            if(automatic){
                if(dial){live.Done(0);sys.Record(live);}
                monitor=o.Retry;due=0;
            }else{
                await Task.Run(delegate{
                    try{
                        if(keep)sys.Store(o.Item,new DialCredentials(account,pass));
                        else if(p!=null)sys.ClearCredentials(p);
                    }catch(Exception e){
                        Program.Log("credentials_write_error",e.HResult);
                        throw new Exception("網路已連線，但帳密沒有存成功。請再按一次「儲存設定」");
                    }
                    try{sys.Apply(o);}catch(Exception e){
                        Program.Log("schedule_error",e.HResult);
                        throw new Exception("網路已連線，但自動撥號沒有設定成功。錯誤碼 0x"+e.HResult.ToString("X8"));
                    }
                });
                Program.Log("apply_ok",dial?1:0);
                previous=o;paused=false;auto.IsChecked=o.Auto;retry.IsChecked=o.Retry;
                Watch(o,false,true);
                if(keep){loaded=true;dirty=false;}
            }
            hide=dial;
            Observe(true);
            if(!dial&&!automatic)View("已連線",keep?"設定已儲存"+NextBoot():"沒有儲存帳密",Green);
        }catch(Exception e){
            Program.Log("submit_error",e.HResult);
            if(stopping)Stopped();
            else if(automatic)Failure(e);
            else{
                Error(e);
                if(previous!=null&&previous.Enabled&&plan==null)Watch(previous,false,line==1);
            }
        }finally{pass=null;SetBusy(false);}
        if(hide)Connected(true);
    }
    // Which entry the next startup will use, when it is not the one online now.
    string NextBoot(){
        if(previous==null||!previous.Auto||paused)return "";
        var online=sys.Online();
        return online==null||online.Id==previous.Item.Id?"":"，下次開機改用「"+previous.Item.Name+"」";
    }
    // The worker can start dialing between the signal and the hang-up, so repeat until it has left.
    void Halt(bool pendingOnly){
        sys.StopWorker();sys.HangUp(pendingOnly);
        for(int i=0;i<100&&sys.WorkerAlive();i++){System.Threading.Thread.Sleep(100);sys.HangUp(pendingOnly);}
        sys.HangUp(pendingOnly);
    }
    // Stops this attempt only. The next startup still dials.
    async Task StopNow(){
        if(stopping)return;
        stopping=true;initial=monitor=false;
        Program.Log("stop_requested",0);
        go.IsEnabled=false;
        try{await Task.Run(()=>Halt(true));}
        catch(Exception e){Program.Log("stop_error",e.HResult);}
        finally{go.IsEnabled=true;}
        if(!busy)Stopped();
    }
    void Stopped(){
        live.Idle();if(previous!=null&&previous.Enabled&&!previous.Machine)sys.Record(live);
        progress=null;Observe(true);
        View("已停止這次連線",previous!=null&&previous.Enabled&&previous.Auto&&!paused?"下次開機仍會自動撥號":"",Gray);
    }
    // Stays offline, across restarts, until the user connects again.
    async Task Disconnect(){
        if(busy)return;
        bool set=previous!=null&&previous.Enabled;
        var owner=previous;
        Program.Log("disconnect",set?1:0);
        if(!paused){resumeAuto=set?owner.Auto:auto.IsChecked==true;resumeRetry=set?owner.Retry:retry.IsChecked==true;}
        SetBusy(true);View("正在中斷連線","請稍候",Blue);
        try{
            await Task.Run(delegate{
                // Pause first, otherwise the worker would redial at once.
                if(set)sys.Pause(owner.Machine);
                Halt(false);
                if(sys.Line()!=0)throw new Exception("無法中斷連線，請再試一次");
            });
            StopWatching();paused=true;denied=false;auto.IsChecked=retry.IsChecked=false;
            Observe(true);
        }catch(Exception e){Error(e);}
        finally{SetBusy(false);}
    }
}
