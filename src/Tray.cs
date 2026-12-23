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
    // A version left in the tray would answer instead of this one and hide the update.
    public static bool CloseOlder(){
        var me=Process.GetCurrentProcess();
        foreach(var p in Process.GetProcesses())using(p){
            try{
                if(p.Id==me.Id||p.SessionId!=me.SessionId||!p.ProcessName.StartsWith("PPPoE",StringComparison.OrdinalIgnoreCase))continue;
                var info=p.MainModule.FileVersionInfo;
                if(info.FileDescription!="PPPoE Dialer"||info.FileVersion==Program.VERSION+".0")continue;
                if(MessageBox.Show("舊版 v"+info.FileVersion.Substring(0,info.FileVersion.LastIndexOf('.'))+" 還在執行。要關閉舊版並開啟 v"+Program.VERSION+" 嗎？\n目前的網路連線不會中斷。",
                    "寬頻自動撥號",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return false;
                p.Kill();p.WaitForExit(5000);Program.Log("older_closed",0);
            }catch(Exception e){Program.Log("older_check",e.HResult);}
        }
        return true;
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
    internal readonly Stopwatch elapsed=new Stopwatch();
    long due,nextPoll,watchFrom;
    int line;
    bool exiting,initial,monitor,started,stopping;
    RetryPolicy policy=new RetryPolicy();
    Options plan;
    Live live=new Live();       // this window's own automatic dialing
    Live progress;              // whichever automatic dialing is in progress
    string shown="",observed="";
    // Waiting for the first connection, or retrying after a failure.
    bool AutoDialing {get{return progress!=null&&progress.Phase!=0&&line!=1;}}
    internal void AttachTray(bool login,bool test=false){
        tray=new DialerTray(test,Restore,Quit,RefreshTray);
        Win.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
            if(!exiting){e.Cancel=true;HideToTray();}
        };
        Win.Closed+=delegate{clock.Stop();exiting=true;tray.Dispose();};
        if(Confirm==null)Confirm=Ask;
        clock.Tick+=async delegate{await Poll();};
        Win.ContentRendered+=async delegate{
            if(started)return;
            started=true;elapsed.Start();
            if(login)Login();else Watch(previous,false,false);
            clock.Start();
            if(!login)await Upgrade();
        };
    }
    async Task Upgrade(){
        var o=previous;if(o==null||!o.Enabled)return;
        try{if(await Task.Run(()=>sys.Ensure(o)))Observe(true);}
        catch(Exception e){Program.Log("task_refresh_error",e.HResult);View("自動撥號需要重新設定","無法更新開機設定，請按「"+go.Content+"」",Red);}
    }
    public void Login(){
        if(exiting||busy||initial)return;
        var o=sys.Read(false);
        if(o==null||!o.Enabled||o.Machine)return;
        previous=o;Watch(o,true,false);
        if(!o.Auto){HideToTray();return;}
        if(!Win.IsVisible)Restore();
        if(!Active()){Observe(true);return;}
        try{
            line=sys.Line();
            if(line==1){Program.Log("already_connected",0);monitor=o.Retry;Observe(true);Connected(true);return;}
            if(chosen==null||chosen.Id!=o.Item.Id||dirty){
                initial=monitor=false;Program.Log("login_selection_changed",1);
                View("尚未連線","設定已變更，請確認後再連線",Gray);Refresh();return;
            }
            Fill(sys.Saved(chosen));
            Program.Log("credentials_loaded",0);
            automaticClick=o;
            try{go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,go));}
            finally{automaticClick=null;}
        }catch(Exception ex){Program.Log("login_load_error",ex.HResult);Failure(ex);}
    }
    void Watch(Options o,bool login,bool alreadyConnected){
        plan=o;policy=new RetryPolicy();stopping=false;
        if(alreadyConnected)policy.Connected();
        bool personal=o!=null&&o.Enabled&&!o.Machine&&!paused;
        initial=personal&&login&&o.Auto;
        monitor=personal&&(initial||o.Retry);
        if(o!=null&&!o.Machine){live=sys.Progress(false);live.Idle();}
        nextPoll=due=0;watchFrom=elapsed.ElapsedMilliseconds;
    }
    void StopWatching(){initial=monitor=false;plan=null;}
    void HideToTray(){
        if(!Win.IsVisible)return;
        show.IsChecked=false;ClosePopup();
        Win.Hide();
        Program.Log("tray_hidden",0);
    }
    public void Restore(){
        if(exiting)return;
        Win.WindowState=WindowState.Normal;Win.Show();
        if(Win.ShowActivated)Win.Activate();
        Program.Log("tray_restored",0);RefreshTray();
    }
    public void SessionEnding(){exiting=true;clock.Stop();}
    internal void Quit(){
        if(exiting)return;
        exiting=true;clock.Stop();monitor=initial=false;
        Program.Log("tray_exit",busy?1:0);
        if(!busy)Win.Close();
    }
    void SetBusy(bool value){
        busy=value;
        if(value){show.IsChecked=false;ClosePopup();if(tray!=null)tray.Update(2);}
        else if(exiting){Win.Close();return;}
        else nextPoll=0;
        Refresh();
    }
    void Connected(bool hide){
        policy.Connected();initial=false;
        if(tray!=null)tray.Update(1);
        if(hide&&!exiting&&tray!=null)HideToTray();
    }
    void RefreshTray(){if(!busy)Observe(false);}
    bool Active(){
        if(!monitor||plan==null)return false;
        var current=sys.Read(false);
        if(current==null||!current.Enabled||current.Token!=plan.Token||sys.Paused(false)){
            StopWatching();Program.Log("monitor_stopped",0);
            paused=current!=null&&current.Enabled&&sys.Paused(false);
            if(paused){resumeAuto=current.Auto;resumeRetry=current.Retry;auto.IsChecked=retry.IsChecked=false;}
            return false;
        }
        return true;
    }
    // Shows the actual state. A message from the last action stays until something changes.
    void Observe(bool force){
        try{
            line=sys.Line();
            bool machine=previous!=null&&previous.Enabled&&previous.Machine;
            var v=machine?sys.Progress(true):plan!=null&&!plan.Machine?live:sys.Progress(false);
            bool running=machine?sys.WorkerAlive():monitor||busy;
            progress=running&&v.Phase!=0?v:null;
            if(tray!=null)tray.Update(line==0&&AutoDialing?2:line);
            ShowLast(v);
            string key=line+"|"+v.LastTime.Ticks+"|"+paused+"|"+(progress==null?0:progress.Phase);
            if(force||AutoDialing||key!=observed)Describe(v);
            observed=key;
        }catch(Exception e){
            if(tray!=null)tray.Update(-1);
            Program.Log("state_error",e.HResult);
            if(force)Error(e);
        }
        Refresh();
    }
    void Describe(Live v){
        denied=false;
        bool automated=previous!=null&&previous.Enabled&&!paused;
        if(line==1){
            var online=sys.Online();string name=online==null?"":online.Name;
            View("已連線",(previous==null||!previous.Enabled?"使用 Windows 現有的「"+name+"」":name)+NextBoot(),Green);
        }else if(progress!=null&&progress.Phase==1)View("正在自動連線","第 "+progress.Attempt+" 次嘗試",Blue);
        else if(progress!=null){
            int wait=Math.Max(1,(int)Math.Ceiling((progress.Next-DateTime.UtcNow).TotalSeconds));
            View("正在自動連線",Reason(progress.Code)+(progress.Code>0?"（"+progress.Code+"）":"")+"，"+wait+" 秒後第 "+(progress.Attempt+1)+" 次嘗試",Blue);
        }else if(line==2)View("正在連線","請稍候",Blue);
        else if(paused)View("已中斷連線",(chosen==null?"":"「"+chosen.Name+"」")+"已中斷，開機不會自動連線",Gray);
        else if(automated&&v.LastTime!=DateTime.MinValue&&v.LastCode!=0){
            denied=DialError.Denied(v.LastCode);
            string tail=previous.Auto?"。下次開機仍會自動撥號":"";
            if(denied)View("帳號或密碼不正確","已嘗試 3 次，這次先停止"+tail,Red);
            else View("自動連線失敗",Reason(v.LastCode)+(v.LastCode>0?"（"+v.LastCode+"）":"")+tail,Red);
        }else if(chosen==null)View("尚未連線","輸入帳號密碼後，會自動建立寬頻連線",Gray);
        else if(previous!=null&&previous.Item.Id==chosen.Id&&previous.Remember&&!loaded&&!dirty)View("尚未連線","讀不到已儲存的密碼，請重新輸入一次",Gray);
        else View("尚未連線",(previous!=null&&previous.Item.Id==chosen.Id?"":"已找到")+"「"+chosen.Name+"」"+(user.Text.Length>0&&!dirty?"，帳號已自動帶入":""),Gray);
    }
    void ShowLast(Live v){
        if(progress!=null&&line!=1){last.Text="進行中";last.Foreground=Paint(Blue);return;}
        if(v.LastTime==DateTime.MinValue){last.Text="尚未執行";last.Foreground=Paint(Muted);return;}
        last.Text=v.LastTime.ToLocalTime().ToString("MM\\/dd HH:mm")+"　"+(v.LastCode==0?"成功":v.LastCode>0?"失敗（"+v.LastCode+"）":"失敗");
        last.Foreground=Paint(v.LastCode==0?Green:Red);
    }
    void Failure(Exception e){
        var d=e as DialError;int code=d==null?e.HResult:d.Code;
        Program.Log("dial_error",code);
        if(plan==null){Error(e);return;}
        if(code==600){due=elapsed.ElapsedMilliseconds+3000;return;}
        int delay=policy.Delay(code);
        if(policy.GiveUp(plan.Retry,(elapsed.ElapsedMilliseconds-watchFrom)/1000.0)){
            live.Done(code);initial=monitor=false;Program.Log("gave_up",code);
        }else{
            live.Waiting(code,delay);due=elapsed.ElapsedMilliseconds+delay*1000L;
            Program.Log("retry_seconds",delay);
        }
        try{sys.Record(live);}catch(Exception ex){Program.Log("live_error",ex.HResult);}
        Observe(true);
    }
    async Task Poll(){
        if(exiting||busy||stopping&&!go.IsEnabled)return;
        long now=elapsed.ElapsedMilliseconds;
        if(now<nextPoll)return;
        nextPoll=now+(Win.IsVisible?1000:3000);
        bool active=false;
        try{active=Active();}catch(Exception e){Program.Log("settings_error",e.HResult);}
        Observe(false);
        if(!active)return;
        if(line==1){
            bool hide=initial;
            if(live.Phase!=0){live.Idle();Observe(true);}
            Connected(hide);due=0;monitor=plan.Retry;return;
        }
        if(now<due||!policy.Need(initial,plan.Retry,false,line))return;
        bool hideAfter=initial;var item=plan.Item;
        live.Dialing();SetBusy(true);
        View("正在自動連線","第 "+live.Attempt+" 次嘗試",Blue);
        Program.Log("worker_dial",live.Attempt);
        try{
            sys.Record(live);
            await Task.Run(()=>sys.DialStored(item));
            Program.Log("connected",0);
            line=1;live.Done(0);sys.Record(live);monitor=plan!=null&&plan.Retry;due=0;
            if(!loaded&&!dirty)try{Fill(sys.Saved(item));}catch(Exception){}
            Observe(true);Connected(hideAfter);
        }catch(Exception ex){
            if(stopping)Stopped();else Failure(ex);
        }finally{SetBusy(false);}
    }
}
