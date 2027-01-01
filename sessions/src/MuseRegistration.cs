using System;
using System.IO;
using System.Linq;

namespace UsageSessions
{
    // 01 keeps its existing local meter. Additional rows are private login
    // entries, never quota sources in the shared snapshot.
    internal sealed class MuseRegistration : IDisposable
    {
        readonly PersonalBook book;
        readonly AutoQuota links;
        readonly int slot;
        PersonalEntry staged;
        string mainStage;
        internal bool Direct { get { return links!=null; } }
        internal bool Main { get { return slot==1; } }
        internal string Number { get { return slot.ToString("00"); } }
        internal bool Paused { get { return Main && Direct && !links.MuseSource.Enabled; } }
        internal bool Linked { get { return Main?MuseLink.Registered:book.Get(slot,"Muse")!=null; } }
        internal string RowName { get { return Main?"":book.RowName(slot); } }

        internal MuseRegistration(int number,PersonalBook accounts,AutoQuota quota){
            if(number<1 || number>PersonalBook.Max || (number!=1 && (accounts==null || accounts.Failed || quota==null)))
                throw new ArgumentException();
            slot=number; book=accounts; links=quota;
        }
        internal string Start(){
            Cancel();
            if(Main){
                mainStage=MuseLink.Stage();
                return MuseLink.Profile(mainStage);
            }
            staged=new PersonalEntry{Slot=slot,Provider="Muse",Name=RowName};
            return new ProfileRun(staged,true).MuseFolder;
        }
        internal void Cancel(){
            if(mainStage!=null){MuseLink.Retire(mainStage);mainStage=null;}
            if(staged!=null){book.ForgetLogin(staged);staged=null;}
        }
        public void Dispose(){Cancel();}

        void MainChange(bool connect,Action apply){
            bool change=Direct && links.MuseSource.Enabled!=connect;
            if(change)links.Set(links.Flags(),null,connect);
            try{apply();}
            catch{
                if(change)links.Set(links.Flags(),null,!connect);
                throw;
            }
        }
        internal void Resume(){
            if(!Paused || !Linked)throw new InvalidOperationException();
            links.Set(links.Flags(),null,true);
        }
        internal void Commit(Quota q){
            DateTime now=DateTime.UtcNow;
            if(!ProfileRun.MuseReading(q,now) ||
                !(q.Detail??"").StartsWith("Muse 公式 Web",StringComparison.Ordinal))throw new InvalidDataException();
            if(Main){
                if(mainStage==null)throw new InvalidOperationException();
                MainChange(true,()=>MuseLink.Commit(mainStage,q));
                mainStage=null;
                if(Direct)links.MuseSource.SeedMuse(q);
                return;
            }
            if(staged==null)throw new InvalidOperationException();
            var old=book.Get(slot,"Muse");
            staged.Initial=new PersonalReading{Provider="Muse",Kind="login",Slot=slot,Name=staged.Name,
                Status="公式 Web 取得済み",Quotas={q}};
            book.Save(staged,false);
            staged=null;
            book.ForgetLogin(old);
        }
        internal void Disconnect(){
            if(Main)MainChange(false,MuseLink.Detach);
            else{
                var old=book.Get(slot,"Muse");
                if(old==null)throw new InvalidOperationException();
                book.Save(old,true);
                book.ForgetLogin(old);
            }
        }
        internal Quota Latest(){
            string status;
            return Latest(out status);
        }
        internal Quota Latest(out string status){
            status="";
            if(!Direct)return null;
            if(Main){
                var q=links.MuseSource.Values().FirstOrDefault();
                if(q==null)status=links.MuseSource.Status;
                return q;
            }
            var row=book.MuseView(slot,DateTime.UtcNow);
            status=row==null?"連携を確認してください":row.Status;
            return row==null?null:row.Quotas.FirstOrDefault();
        }
    }
}
