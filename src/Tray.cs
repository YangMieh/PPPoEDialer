using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Security.Principal;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

sealed class DesktopInstance : IDisposable {
    readonly EventWaitHandle open,login;
    RegisteredWaitHandle openWait,loginWait;
    public readonly bool First;
    public DesktopInstance(){
        string key=@"Local\YangMieh.PPPoEDialer.UI."+WindowsIdentity.GetCurrent().User.Value;
        open=new EventWaitHandle(false,EventResetMode.AutoReset,key,out First);
        login=new EventWaitHandle(false,EventResetMode.AutoReset,key+".login");
    }
    public void Signal(bool scheduled){(scheduled?login:open).Set();}
    public void Listen(Form f){
        openWait=ThreadPool.RegisterWaitForSingleObject(open,delegate{f.Win.Dispatcher.BeginInvoke(new Action(f.Restore));},null,-1,false);
        loginWait=ThreadPool.RegisterWaitForSingleObject(login,delegate{f.Win.Dispatcher.BeginInvoke(new Action(f.Login));},null,-1,false);
    }
    public void Dispose(){
        if(openWait!=null)openWait.Unregister(null);
        if(loginWait!=null)loginWait.Unregister(null);
        open.Dispose();login.Dispose();
    }
}

sealed class DialerTray : IDisposable {
    readonly Forms.NotifyIcon icon;
    readonly Drawing.Icon picture;
    readonly Drawing.Font font;
    internal readonly Forms.ContextMenuStrip Menu;
    readonly Forms.ToolStripMenuItem state;
    public DialerTray(bool test,Action restore,Action quit,Action refresh){
        font=new Drawing.Font("Microsoft JhengHei UI",10f);
        Menu=new Forms.ContextMenuStrip{ShowImageMargin=false,ShowCheckMargin=false,Font=font};
        state=new Forms.ToolStripMenuItem("連線狀態：已斷線",null,delegate{restore();});
        Menu.Items.Add(state);
        Menu.Items.Add(new Forms.ToolStripMenuItem("結束",null,delegate{quit();}));
        Menu.Opening+=delegate{refresh();};
        picture=Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
        icon=new Forms.NotifyIcon{Icon=picture,ContextMenuStrip=Menu};
        icon.MouseClick+=delegate(object sender,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)restore();};
        Update(0);
        if(!test)icon.Visible=true;
    }
    internal Drawing.Icon Picture {get{return icon.Icon;}}
    public void Update(int value){
        string text=value==1?"已連線":value==2?"正在連線":value==0?"已斷線":"狀態不明";
        state.Text="連線狀態："+text;
        icon.Text="寬頻自動撥號 · "+text;
    }
    public void Dispose(){
        icon.Visible=false;icon.Dispose();Menu.Dispose();picture.Dispose();font.Dispose();
    }
}

sealed partial class Form {
    internal DialerTray tray;
    readonly DispatcherTimer clock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};
    readonly Stopwatch elapsed=new Stopwatch();
    long due,nextPoll;
    bool exiting,submitting,initial,monitor,started;
    RetryPolicy policy=new RetryPolicy();
    Options plan;
    // The off-screen UI tests inject a fake connection, settings and clock-independent RAS state.
    internal Func<Profile,int> StateOf=Ras.State;
    internal Func<Options> ReadPersonal=delegate{return Options.Read(false);};
    internal Func<bool> IsPaused=delegate{return Options.Flag(false,"Paused");};
    internal Func<Profile,Task> DialSaved=p=>Task.Run(()=>Worker.DialStored(p));
    internal Action PauseDial=delegate{Options.Pause(false,true);};
    internal void AttachTray(bool login){
        tray=new DialerTray(test,Restore,Quit,RefreshTray);
        Win.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
            if(!exiting){e.Cancel=true;HideToTray();}
        };
        Win.Closed+=delegate{clock.Stop();exiting=true;tray.Dispose();};
        // Editing after a failed initial attempt cancels pending startup retries.
        foreach(var field in new[]{entry,user,visible})field.TextChanged+=delegate{CancelInitial();};
        secret.PasswordChanged+=delegate{CancelInitial();};
        foreach(var option in new[]{show,remember,auto,boot,retry})option.Click+=delegate{CancelInitial();};
        choices.DropDownOpened+=delegate{CancelInitial();};
        choices.SelectionChanged+=delegate{CancelInitial();};
        create.Click+=delegate{CancelInitial();};existing.Click+=delegate{CancelInitial();};
        manage.Click+=delegate{CancelInitial();};
        clock.Tick+=async delegate{await Poll();};
        Win.ContentRendered+=delegate{
            if(started)return;
            started=true;elapsed.Start();
            if(login)Login();else Watch(previous,false,false);
            clock.Start();
        };
    }
    public void Login(){
        if(exiting||busy||submitting||initial)return;
        try{
            var o=ReadPersonal();
            if(o==null||!o.Enabled||o.Machine)return;
            previous=o;Watch(o,true,false);
            if(!o.Auto){HideToTray();return;}
            if(!Win.IsVisible)Restore();
            if(IsPaused()){
                monitor=initial=false;
                Program.Log("login_paused",1);
                Status("自動撥號已暫停，請確認後重新套用。",1);
                return;
            }
            if(IsNew||Selected==null||Selected.Id!=o.Item.Id||Selected.Shared||dirty){
                initial=monitor=false;
                Status("請確認個人連線和帳密，再按「套用並連線」。",1);
                Program.Log("login_selection_changed",1);return;
            }
            if(!Active())return;
            Fill(ReadSaved(Selected));
            Program.Log("credentials_loaded",0);
            if(StateOf(Selected)==1){
                Program.Log("already_connected",0);Status("已連線",2);
                monitor=o.Retry;Connected(true);return;
            }
            automaticClick=o;
            try{go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,go));}
            finally{automaticClick=null;}
        }catch(Exception ex){monitor=initial=false;Program.Log("login_load_error",ex.HResult);Error(ex);}
    }
    void Watch(Options o,bool login,bool alreadyConnected){
        plan=o;policy=new RetryPolicy();
        if(alreadyConnected)policy.Connected();
        bool personal=o!=null&&o.Enabled&&!o.Machine;
        initial=personal&&login&&o.Auto;
        monitor=personal&&(initial||o.Retry);
        nextPoll=due=0;
    }
    void StopWatching(bool all){
        if(plan!=null&&plan.Machine==all){initial=monitor=false;plan=null;}
    }
    void CancelInitial(){
        if(!initial||busy||exiting||editing||masking)return;
        initial=monitor=false;
        Program.Log("login_cancelled",0);
        Status("已取消本次自動撥號，按「套用並連線」可立即連線。",0);
    }
    void HideToTray(){
        if(!Win.IsVisible)return;
        if(show.IsChecked==true)show.IsChecked=false;
        Win.Hide();
        Program.Log("tray_hidden",0);
    }
    public void Restore(){
        if(exiting)return;
        Win.WindowState=WindowState.Normal;Win.Show();
        if(!test)Win.Activate();
        RefreshTray();Program.Log("tray_restored",0);
    }
    public void SessionEnding(){exiting=true;clock.Stop();}
    internal void Quit(){
        if(exiting)return;
        exiting=true;clock.Stop();monitor=initial=false;
        Program.Log("tray_exit",busy?1:0);
        if(!busy&&!submitting)Win.Close();
    }
    void SetBusy(bool value){
        busy=value;((UIElement)Win.Content).IsEnabled=!value;
        if(value){show.IsChecked=false;if(tray!=null)tray.Update(2);}
        else if(exiting)Win.Close();
        else nextPoll=0;
    }
    void Connected(bool hide){
        policy.Connected();initial=false;
        if(tray!=null)tray.Update(1);
        if(hide&&!exiting&&tray!=null)HideToTray();
    }
    Profile Target {get{return plan!=null?plan.Item:!IsNew?Selected:null;}}
    void RefreshTray(){
        try{var p=Target;tray.Update(busy?2:p==null?0:StateOf(p));}
        catch(Exception e){tray.Update(-1);Program.Log("tray_state_error",e.HResult);}
    }
    bool Active(){
        if(!monitor||plan==null)return false;
        var current=ReadPersonal();
        if(current==null||!current.Enabled||current.Token!=plan.Token||current.Item.Id!=plan.Item.Id||IsPaused()){
            monitor=initial=false;
            Program.Log("monitor_stopped",0);
            Status("自動撥號已暫停或設定已變更，請確認設定。",1);
            return false;
        }
        return true;
    }
    void Failure(Exception e){
        var d=e as DialError;
        int code=d==null?e.HResult:d.Code;
        Program.Log("dial_error",code);
        if(code==600){due=elapsed.ElapsedMilliseconds+3000;Status("正在等待連線完成…",0);return;}
        int delay=policy.Delay(code);
        if(d==null||policy.Blocked||!plan.Retry){
            initial=monitor=false;
            if(policy.Blocked)try{PauseDial();}catch(Exception ex){Program.Log("pause_error",ex.HResult);}
            Error(e);
        }else{
            due=elapsed.ElapsedMilliseconds+delay*1000;
            Program.Log("retry_seconds",delay);
            Status("撥號失敗（"+code+"），"+delay+" 秒後重試",1);
        }
    }
    async Task Poll(){
        if(exiting||busy||submitting)return;
        long now=elapsed.ElapsedMilliseconds;
        if(now<nextPoll)return;
        nextPoll=now+3000;
        try{
            var p=Target;
            if(p==null){tray.Update(0);return;}
            bool active=Active();
            int state=StateOf(p);
            tray.Update(state);
            if(active&&state==1){
                bool hide=initial;
                if(hide)Program.Log("already_connected",0);
                if(!policy.Seen||hide)Status("已連線",2);
                Connected(hide);due=0;monitor=plan.Retry;
            }
            if(!IsNew&&Selected!=null&&Selected.Id==p.Id&&
                (status.Text=="已連線"||status.Text=="尚未連線"||status.Text=="連線處理中"||status.Text.StartsWith("已連線，"))){
                Status(state==1?"已連線":state==2?"連線處理中":"尚未連線",state==1?2:0);
            }
            if(!active||state==1||now<due)return;
            if(state==2){Status("連線處理中",0);return;}
            if(!policy.Need(initial,plan.Retry,false,state))return;
            bool hideAfter=initial;
            SetBusy(true);
            Status("正在連線，請稍候…",3);
            Program.Log("worker_dial",0);
            try{
                await DialSaved(p);
                Program.Log("connected",0);
                monitor=plan.Retry;due=0;
                Status("已連線",2);
                Connected(hideAfter);
            }catch(Exception ex){
                tray.Update(0);Failure(ex);
            }finally{SetBusy(false);}
        }catch(Exception ex){
            tray.Update(-1);
            if(monitor&&plan!=null)Failure(ex);else Program.Log("tray_state_error",ex.HResult);
        }
    }
}
