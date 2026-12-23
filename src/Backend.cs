using System;
using System.Collections.Generic;
using System.Linq;

// Everything the window does to Windows. The off-screen UI tests replace it with a simulation.
class Backend {
    public virtual List<Profile> Profiles(){return Ras.Profiles();}
    public virtual string Account(Profile p){return Ras.Account(p);}
    public virtual int Line(){return Ras.Line();}
    // Name and entry of the connected session, if any.
    public virtual Profile Online(){
        var s=Ras.Sessions().FirstOrDefault(i=>i.Up);
        return s==null?null:new Profile{Name=s.Name,Id=s.Id};
    }
    public virtual Profile Create(string name,bool shared){return Ras.Create(name,shared);}
    public virtual void Dial(Profile p,string account,string pass){Ras.Verify(p);Ras.Dial(p,account,pass);}
    public virtual void DialStored(Profile p){Worker.DialStored(p);}
    public virtual void HangUp(bool pendingOnly){Ras.HangUp(pendingOnly);}
    public virtual DialCredentials Saved(Profile p){return CredentialStore.For(p).Required(p);}
    public virtual void Store(Profile p,DialCredentials data){CredentialStore.For(p).Save(p,data);}
    public virtual void ClearCredentials(Profile p){Options.ClearCredentials(p);}
    public virtual Options Read(bool machine){return Options.Read(machine);}
    public virtual bool Paused(bool machine){return Options.Paused(machine);}
    public virtual void Pause(bool machine){Options.Pause(machine,true);}
    public virtual void Apply(Options o){o.Apply();}
    public virtual bool Ensure(Options o){return o.Ensure();}
    public virtual void Forget(Options o){Options.Forget(o);}
    public virtual bool WorkerAlive(){return Worker.Alive();}
    public virtual void StopWorker(){Worker.Stop();}
    public virtual Live Progress(bool machine){return Live.Read(machine);}
    public virtual void Record(Live v){v.Save(false);}
    public virtual bool SameUser(){return Options.SameDesktopAccount();}
}
