using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace UsageSessions
{
    // Synthetic balances and off-screen controls only. No browser or saved profiles.
    internal static class DuetGridTests
    {
        const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
        static int checks;
        static void Check(bool ok,string label){
            if(!ok)throw new Exception("Duet grid: "+label);
            checks++;
        }
        static object Field(TeamGrid t,string name){
            var f=typeof(TeamGrid).GetField(name,Private);
            return f==null?typeof(TeamGrid).GetProperty(name,Private).GetValue(t,null):f.GetValue(t);
        }
        static object Run(TeamGrid t,string name,params object[] args){
            return typeof(TeamGrid).GetMethod(name,Private).Invoke(t,args);
        }
        static int Center(TeamGrid t,string ai){
            int i=t.Sources.IndexOf(ai);
            return ((int)Run(t,"Step",i)+(int)Run(t,"ColumnEnd",i))/2;
        }
        static DuetCredits Sample(int slot){
            var now=DateTime.UtcNow;
            string tomorrow="日月火水木金土"[(int)now.ToLocalTime().AddDays(1).DayOfWeek]+"曜 ";
            return new DuetCredits{Used=slot+73.27m,Limit=350,DayUsed=slot+4.38m,DayLimit=60,
                Reset=tomorrow+"11:30",DayReset=tomorrow+"9:30",Seen=now,Desktop=slot==0,WebProfile=slot>0};
        }
        static void Test(int width,int budget,bool tight,float scale,int links,bool pc){
            using(var t=new TeamGrid(scale)){
                int opened=-1;
                t.EditDuet=slot=>opened=slot;
                for(int i=1;i<=links;i++){
                    int slot=links==1?2:i;
                    t.Credits.Add(new DuetCell{Slot=slot,Value=Sample(slot),Linked=true});
                }
                t.SetLocal(new Snapshot{ShowDuet=pc,Duet=Sample(0),Loaded=DateTime.Now},
                    new List<AccountData>(),new Dictionary<string,string>(),"");
                Func<int,int> px=v=>(int)Math.Round(v*scale);
                int height=t.MeasureHeight(width,budget,tight);
                Check(height<=budget,"height");
                t.Size=new Size(px(width),px(height));
                t.CreateControl();
                int first=(int)Field(t,"head"),main=(int)Field(t,"primaryHeight"),step=(int)Field(t,"accountRow");
                int band=(int)Field(t,"duetHeight"),left=(int)Field(t,"CreditLeft"),w=(int)Field(t,"CreditWidth");
                Check((band>0)==(pc && links<10),"PC band");
                Check(t.PersonalCount==Math.Min(10,links+1) && t.NextSlot()==(links==10?0:links+2),"Duet-only occupied rows");
                Check(t.Sources.SequenceEqual(Feeds.QuotaSources.Concat(new[]{WorkAi.Copilot,WorkAi.Gemini})) && w>0 &&
                    left==(int)Run(t,"ColumnEnd",1) && left+w==(int)Run(t,"Step",2),
                    "Duet remains separate from home providers");
                int x=px(left+w/2);
                var hover=(ToolTip)Field(t,"hover");
                for(int i=1;i<=10;i++){
                    int y=px(first+(i==1?main/2:main+band+(i-2)*step+step/2));
                    string ai;
                    Check(t.AccountHit(new Point(x,y),out ai)==i && ai==TeamGrid.DuetColumn,"row "+i);
                    Check(t.AccountHit(new Point(px(left-4),y),out ai)==i && ai=="Claude Code","left");
                    Check(t.AccountHit(new Point(px(left+w+4),y),out ai)==i && ai=="Grok","right");
                    Run(t,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,x,y,0));
                    string text=hover.GetToolTip(t);
                    var sample=Sample(i);
                    Check((links==10 || links==1 && i==2)?text.Contains(DuetCredits.Amount(sample.Limit-sample.Used)) &&
                        text.Contains(DuetCredits.Amount(sample.DayLimit-sample.DayUsed)) && text.Contains(sample.DayReset) &&
                        text.Contains(sample.Reset):text.Contains("連携") && !text.Contains("$"),"own hint "+i);
                    Run(t,"OnMouseClick",new MouseEventArgs(MouseButtons.Left,1,x,y,0));
                    Check(opened==i,"click "+i);
                }
                Run(t,"OnKeyDown",new KeyEventArgs(Keys.Home));
                Run(t,"OnKeyDown",new KeyEventArgs(Keys.Space));
                Check(opened==1,"keyboard first");
                Run(t,"OnKeyDown",new KeyEventArgs(Keys.Down));
                Run(t,"OnKeyDown",new KeyEventArgs(Keys.Left));
                Check((string)Field(t,"focusAI")=="Claude Code","left key");
                Run(t,"OnKeyDown",new KeyEventArgs(Keys.Right));
                Run(t,"OnKeyDown",new KeyEventArgs(Keys.Enter));
                Check(opened==2,"keyboard second");
                if(links>0){
                    var weekly=t.Credits[0];
                    var week=TeamGrid.CreditReset(weekly.Value,false);
                    var day=TeamGrid.CreditReset(weekly.Value,true);
                    Check(week.Hour==11 && week.Minute==30 && day.Hour==9 && day.Minute==30,"separate weekly and daily dates");
                    weekly.Value.DayLimit=weekly.Value.DayUsed=0;
                    Check(TeamGrid.CreditReset(weekly.Value,true)==DateTime.MinValue &&
                        TeamGrid.CreditReset(weekly.Value,false)==week,"no daily rollover without daily credit");
                    weekly.Value.DayReset="";
                    string note=(string)Run(t,"CreditHint",weekly.Slot,DateTime.UtcNow);
                    Check(note.Contains("24時間枠の表示なし") && !note.Contains("$0") &&
                        note.Contains(DuetCredits.Amount(weekly.Value.Limit-weekly.Value.Used)),"weekly only");
                    weekly.Value.DayUsed=1;
                    Check(!((string)Run(t,"CreditHint",weekly.Slot,DateTime.UtcNow)).Contains("$"),"invalid day usage");
                    weekly.Value.DayUsed=0;
                }
                foreach(int metric in new[]{0,1}){
                    t.Metric=metric;t.Rebuild();t.MeasureHeight(width,budget,tight);
                    using(var b=new Bitmap(t.Width,t.Height)){
                        t.DrawToBitmap(b,t.ClientRectangle);
                    }
                }
                if(links>0){
                    var d=t.Credits[0];
                    d.Value.Seen=DateTime.UtcNow.AddMinutes(-11);
                    Check(!((string)Run(t,"CreditHint",d.Slot,DateTime.UtcNow)).Contains("$"),"stale");
                    d.Value=d.Value.LastSeen();d.Status="接続を確認してください";
                    string hint=(string)Run(t,"CreditHint",d.Slot,DateTime.UtcNow);
                    Check(hint.Contains("前回の記録") && hint.Contains(d.Status) && hint.Contains("$"),"labelled history");
                    d.Value=null;d.Status="再ログイン";
                    Check(((string)Run(t,"CreditHint",d.Slot,DateTime.UtcNow)).Contains("再ログイン"),"status");
                }
                t.SetPeople(new List<MemberUsage>{new MemberUsage{Name="Demo"}},DateTime.UtcNow,false);
                t.MeasureHeight(width,budget,tight);
                Run(t,"OnKeyDown",new KeyEventArgs(Keys.End));
                Run(t,"OnKeyDown",new KeyEventArgs(Keys.Down));
                Check((string)Field(t,"focusAI")=="Claude Code" && (string)Field(t,"focusName")=="Demo" &&
                    !(t.AccessibleDescription??"").Contains("$"),"no personal credits on shared rows");
                opened=-1;
                Run(t,"OnMouseClick",new MouseEventArgs(MouseButtons.Left,1,x,px((int)Field(t,"SelfBottom")+10),0));
                Check(opened==-1,"no personal action on shared rows");
                t.SetPersonal(new List<PersonalReading>{new PersonalReading{Provider="Claude Code",Slot=1}},false);
                t.MeasureHeight(width,budget,tight);
                Check((int)Field(t,"duetHeight")==0,"PC account is separate");
                t.Metric=3;t.Rebuild();t.MeasureHeight(width,budget,tight);
                Check((int)Field(t,"CreditWidth")==0,"other metrics");
                t.Metric=0;t.Rebuild();t.MeasureHeight(width,budget,tight);
                Run(t,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,x,px(first+5),0));
                t.HideMembers(true);
                Check(hover.GetToolTip(t)=="" && t.Credits.Count==0 && (int)Field(t,"CreditWidth")==0 &&
                    (string)Run(t,"CreditHint",1,DateTime.UtcNow)=="","hidden");
            }
        }
        static void MuseColumn(int width,float scale){
            using(var t=new TeamGrid(scale)){
                var s=new Snapshot{Loaded=DateTime.Now};
                var q=new Quota{Provider="Muse",Label="週間枠",Remaining=100,MuseTokens="29億",Detail="前回 Muse",
                    Utc=DateTime.UtcNow.AddMinutes(-8),MuseResetDate=DateTime.Today.AddDays(5)};
                s.Quotas.Add(q);
                var manual=new Quota{Provider="Muse",Label="手動枠",Remaining=7,Detail="手動入力",Utc=DateTime.UtcNow};
                s.Quotas.Add(manual);
                Check(TeamGrid.DisplayMeters(s.Quotas).Single()==q && s.Quotas.Contains(manual),"prefer app without removing custom feed");
                Check(TeamGrid.DisplayMeters(new[]{manual}).Single()==manual,"keep manual fallback");
                t.SetLocal(s,new List<AccountData>(),new Dictionary<string,string>(),"");
                Check(t.Sources[6]=="Muse" && t.PageFor("Muse",s)==0,"Muse on first page");
                Check(TeamGrid.Fits(TeamGrid.Scope(q),2) && !TeamGrid.Fits(TeamGrid.Scope(q),1),"weekly filter");
                var date=q.MuseResetDate.ToString("M/d",Activity.Iso);
                Check(TeamGrid.ResetStamp(q)==date && !date.Contains(":"),"local date without invented time");
                Func<int,int> px=v=>(int)Math.Round(v*scale);
                var height=t.MeasureHeight(width,255,true);
                t.Size=new Size(px(width),px(height));t.CreateControl();
                int first=(int)Field(t,"head"),main=(int)Field(t,"primaryHeight"),step=(int)Field(t,"accountRow");
                int x=px(Center(t,"Muse")),y=px(first+main/2);
                string ai;
                Check(main>=64 && height<=255 && t.AccountHit(new Point(x,y),out ai)==1 && ai=="Muse","Muse row hit");
                Run(t,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,x,y,0));
                var hover=(ToolTip)Field(t,"hover");
                string text=hover.GetToolTip(t);
                Check(text.Contains("残り29億トークン") && text.Contains("残り 100%") &&
                      text.Contains("リセット "+date) && text.Contains("前回") &&
                      text.Contains(q.Utc.ToLocalTime().ToString("HH:mm")),"date, tokens, percent and last read");
                if(width==804){
                    using(var mini=new Corner(()=>s,null,true)){
                        var labels=mini.Controls.OfType<Label>().Select(l=>l.Text).ToList();
                        Check(labels.Any(l=>l.StartsWith("Muse")) && labels.Contains("100%") &&
                            labels.Any(l=>l.Contains("前回値")) && labels.Any(l=>l.Contains("リセット "+date)),"tray mini");
                    }
                    using(var report=new QuotaReport(()=>s)){
                        var rows=report.Controls.OfType<DataGridView>().Single().Rows.Cast<DataGridViewRow>();
                        var item=rows.Single(r=>(string)r.Cells[0].Value=="Muse");
                        Check(((string)item.Cells[1].Value).Contains("残り29億トークン") && (string)item.Cells[2].Value=="100%" &&
                            (string)item.Cells[4].Value==date,"all quotas report");
                    }
                }
                var edits=new List<int>();
                t.EditPersonal=(slot,key)=>{Check(key=="Muse","configure local Muse");edits.Add(slot);};
                Run(t,"OnMouseClick",new MouseEventArgs(MouseButtons.Left,1,x,y,0));
                Run(t,"OnKeyDown",new KeyEventArgs(Keys.Down));
                Run(t,"OnKeyDown",new KeyEventArgs(Keys.Enter));
                y=px(first+main+step/2);
                Run(t,"OnMouseClick",new MouseEventArgs(MouseButtons.Left,1,x,y,0));
                Check(edits.SequenceEqual(new[]{1,2,2}) && t.AccessibleDescription.Contains("＋ ログイン"),"first extra Muse login");
                Run(t,"OnKeyDown",new KeyEventArgs(Keys.End));
                Run(t,"OnKeyDown",new KeyEventArgs(Keys.Space));
                Check(edits.Last()==10 && t.AccessibleDescription.Contains("自分 10"),"tenth Muse login");
                using(var b=new Bitmap(t.Width,t.Height))t.DrawToBitmap(b,t.ClientRectangle);
                q.MuseResetDate=DateTime.MinValue;q.MuseTokens="";
                Check(TeamGrid.ResetStamp(q)=="未確認" && TeamGrid.TokenBalance(q)=="","no fabricated values");
                q.ResetUtc=DateTime.Today.AddDays(2).AddHours(23).AddMinutes(58).ToUniversalTime();
                q.Utc=DateTime.UtcNow;q.Remaining=97;q.MuseTokens="2.8B";q.Detail="Muse 公式Web";
                string stamp=q.ResetUtc.ToLocalTime().ToString("M/d HH:mm",Activity.Iso);
                Check(TeamGrid.ResetStamp(q)==stamp && stamp.Contains("23:58"),"precise local reset");
                string caption=(string)Run(t,"Caption","","Muse",true);
                Check(caption.Contains("リセット "+stamp) && caption.Contains("残り2.8Bトークン") &&
                    caption.Contains("Muse 公式ログイン") && caption.Contains(UsageSchedule.Timing("約4分ごと")),"Web meter and setup");
                using(var b=new Bitmap(t.Width,t.Height)){
                    using(var g=Graphics.FromImage(b)){
                        int cell=(int)Run(t,"ColumnEnd",6)-(int)Run(t,"Step",6),span=cell-(cell<118?10:18);
                        var wide=new Quota{Provider="Muse",ResetUtc=new DateTime(2040,12,31,23,59,0,DateTimeKind.Local).ToUniversalTime()};
                        string line=(string)Run(t,"ResetLabel",g,wide,span);
                        if((int)Run(t,"TextWidth",g,"12/31 23:59",Field(t,"small"))<=span)
                            Check(line.EndsWith("12/31 23:59") && (int)Run(t,"TextWidth",g,line,Field(t,"small"))<=span,"complete reset fits");
                        var original=q.ResetUtc;
                        q.ResetUtc=wide.ResetUtc;
                        Check(((string)Run(t,"AccountHint",1,"Muse")).Contains("12/31 23:59"),"complete reset in narrow Muse details");
                        q.ResetUtc=original;
                    }
                    t.DrawToBitmap(b,t.ClientRectangle);
                }
                if(width==804){
                    using(var mini=new Corner(()=>s,null,true)){
                        var label=mini.Controls.OfType<Label>().Single(l=>l.Text.Contains(stamp));
                        Check(label.Text.Contains(stamp) && TextRenderer.MeasureText(label.Text,label.Font).Width<=label.Width,"mini Web reset fits");
                        q.Detail="前回 Muse 公式Web";
                        typeof(Corner).GetMethod("RefreshRows",Private).Invoke(mini,null);
                        Check(mini.Controls.OfType<Label>().Any(l=>l.Text.Contains("前回値")) && label.Text.Contains(stamp) &&
                            (label.Text.Contains("リセット") || label.Text.Contains("次回")) &&
                            TextRenderer.MeasureText(label.Text,label.Font).Width<=label.Width,"mini prior Web reset fits");
                        q.Detail="Muse 公式Web";
                        typeof(Corner).GetMethod("RefreshRows",Private).Invoke(mini,null);
                        Check(!mini.Controls.OfType<Label>().Any(l=>l.Text.Contains("前回値")),"previous mark cleared on recovery");
                        q.Detail="前回 Muse 公式Web";
                    }
                    using(var report=new QuotaReport(()=>s)){
                        var rows=report.Controls.OfType<DataGridView>().Single().Rows.Cast<DataGridViewRow>();
                        var item=rows.Single(r=>(string)r.Cells[0].Value=="Muse");
                        Check(((string)item.Cells[1].Value).Contains("前回") && (string)item.Cells[4].Value==stamp,"report previous Web date and time");
                    }
                }
                t.Metric=4;t.Page=0;
                q.Detail="Muse 公式 Web";q.LocalPlan="Maximum";q.Utc=DateTime.UtcNow;
                t.InvalidateLocal();t.SetLocal(s,new List<AccountData>(),new Dictionary<string,string>(),"");
                Check(t.Sources.Count==9 && t.Sources[6]=="Muse" && t.PageFor("Muse")==0 &&
                    ((string)Run(t,"Caption","","Muse",true)).Contains("プラン Maximum（公式 Web）"),"Muse plan on first page");
                t.Size=new Size(px(width),px(t.MeasureHeight(width,255,width<=850)));
                using(var picture=new Bitmap(t.Width,t.Height))t.DrawToBitmap(picture,t.ClientRectangle);
                q.Detail="前回 Muse 公式 Web";
                t.InvalidateLocal();t.SetLocal(s,new List<AccountData>(),new Dictionary<string,string>(),"");
                Check(!((string)Run(t,"Caption","","Muse",true)).Contains("Maximum"),"no previous plan as current");
                t.Metric=0;t.Rebuild();
                s.Providers.Add("Fixture");
                Check(t.PageFor("Fixture",s)==1,"custom provider page before rendering");
                t.Page=1;t.Rebuild();
                Check(t.Pages==2 && (string)Run(t,"LabelFor",0)=="Fixture" && (int)Field(t,"CreditWidth")==0,
                    "custom provider after both work columns");
                t.Metric=3;t.Rebuild();
                Check(!t.Sources.Contains("Muse") && (string)Run(t,"LabelFor",0)=="Fixture","quota only");
            }
        }
        static void MuseAccounts(int width,int budget,float scale,int linked,bool member){
            using(var t=new TeamGrid(scale)){
                var now=DateTime.UtcNow;
                var s=new Snapshot{Loaded=DateTime.Now};
                var readings=new List<PersonalReading>();
                t.MuseLinked=true;
                for(int i=1;i<=linked;i++){
                    var q=new Quota{Provider="Muse",Label="週間枠",Remaining=i*10,MuseTokens=(3*i)+"億",
                        Utc=now.AddMinutes(-i),ResetUtc=DateTime.Today.AddDays(1).AddHours(13).AddMinutes(10+i).ToUniversalTime(),
                        Detail=(i==4?"前回 ":"")+"Muse 公式 Web"};
                    if(i==1)s.Quotas.Add(q);
                    else readings.Add(new PersonalReading{Slot=i,Name="テスト "+i,Provider="Muse",Kind="login",Status="連携済み",
                        Quotas=new List<Quota>{q}});
                }
                t.SetPersonal(readings,false);
                t.SetLocal(s,new List<AccountData>(),new Dictionary<string,string>(),"");
                if(member)t.SetPeople(Enumerable.Range(1,4).Select(n=>new MemberUsage{Name="テストメンバー "+n}).ToList(),now,false);
                int height=t.MeasureHeight(width,budget,width<=850);
                Check(height<=budget && t.PersonalCount==linked,"height and occupancy");
                Func<int,int> px=v=>(int)Math.Round(v*scale);
                t.Size=new Size(px(width),px(height));t.CreateControl();
                int top=(int)Field(t,"head"),main=(int)Field(t,"primaryHeight");
                int[] heights=(int[])Field(t,"heights");
                if(linked==2 && budget==420)
                    Check(heights[2]>=48 && heights[3]>=24,"show update time under 02 without hiding other rows");
                var bar=(VScrollBar)Field(t,"ownScroll");
                int x=px(Center(t,"Muse")),y=px(top+main/2),opened=0;
                t.EditPersonal=(slot,key)=>{Check(key=="Muse","Muse column dispatch");opened=slot;};
                Run(t,"OnMouseClick",new MouseEventArgs(MouseButtons.Left,1,x,y,0));
                Check(opened==1,"open main");
                if(budget<=255){
                    Check((int)Field(t,"visibleAccounts")<9,"small viewport scroll");
                    Run(t,"OnMouseWheel",new MouseEventArgs(MouseButtons.None,0,x,px(top+main+9),-120));
                    Check(bar.Value==1 && ((VScrollBar)Field(t,"scroll")).Value==0,"self wheel independent of members");
                    Run(t,"OnKeyDown",new KeyEventArgs(Keys.Home));
                    Check(bar.Value==0,"first page");
                }else Check((int)Field(t,"visibleAccounts")==9,"fit all rows");
                for(int i=2;i<=10;i++){
                    Run(t,"OnKeyDown",new KeyEventArgs(Keys.Down));
                    int first=(int)Field(t,"FirstExtra");
                    Check(i>=first && i<first+(int)Field(t,"visibleAccounts"),"focus in viewport");
                    y=px(top+main+Enumerable.Range(first,i-first).Sum(index=>heights[index])+heights[i]/2);
                    string ai;
                    Check(t.AccountHit(new Point(x,y),out ai)==i && ai=="Muse","extra hit "+i);
                    Run(t,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,x,y,0));
                    string text=((ToolTip)Field(t,"hover")).GetToolTip(t);
                    Check(text==t.AccessibleDescription,"same keyboard and mouse information");
                    if(i<=linked){
                        var q=readings[i-2].Quotas.Single();
                        Check(text.Contains("テスト "+i) && text.Contains(TeamGrid.TokenBalance(q))
                            && text.Contains("残り "+q.Percent) && text.Contains("リセット "+TeamGrid.ResetStamp(q))
                            && text.Contains(q.Utc.ToLocalTime().ToString("HH:mm")) && text.Contains("前回")== (i==4)
                            && heights[i]>=32,"row-specific meter "+i);
                    }else Check(text.Contains("＋ ログイン"),"unlinked");
                    opened=0;Run(t,"OnMouseClick",new MouseEventArgs(MouseButtons.Left,1,x,y,0));
                    Check(opened==i,"mouse re-link");
                    opened=0;Run(t,"OnKeyDown",new KeyEventArgs(i%2==0?Keys.Enter:Keys.Space));
                    Check(opened==i,"keyboard re-link");
                }
                foreach(int mode in new[]{0,1}){
                    t.Metric=mode;t.Rebuild();t.MeasureHeight(width,budget,width<=850);
                    using(var b=new Bitmap(t.Width,t.Height))t.DrawToBitmap(b,t.ClientRectangle);
                }
                if(member){
                    Run(t,"OnKeyDown",new KeyEventArgs(Keys.Down));
                    Check((string)Field(t,"focusName")=="テストメンバー 1" && !t.AccessibleDescription.Contains("トークン"),"member privacy");
                    Run(t,"OnKeyDown",new KeyEventArgs(Keys.Up));
                    Check((int)Field(t,"accountFocus")==10,"back from member");
                }
                t.Metric=3;t.Rebuild();t.MeasureHeight(width,budget,true);
                Check(!t.Sources.Contains("Muse") && !bar.Visible,"no Muse login in unrelated metrics");
                t.HideMembers(true);t.MeasureHeight(width,budget,true);
                Check(!t.Personal.Any() && !bar.Visible && !t.AccessibleDescription.Contains("テスト"),"masked");
            }
        }
        static PersonalReading Windows(string provider,int slot,int generation,DateTime now){
            string[] labels;
            switch(provider){
                case "Claude Code": labels=new[]{"5時間","7日","Fable"};break;
                case "Kimi": labels=new[]{"5時間","7日","月間"};break;
                case "Grok": labels=new[]{"週間"};break;
                case "Antigravity": labels=new[]{"Gemini 5時間","Gemini 週間","Claude/GPT 5時間","Claude/GPT 週間"};break;
                default: labels=new[]{"5時間","週間"};break;
            }
            var r=new PersonalReading{Slot=slot,Provider=provider,Name="テスト "+slot,Kind="login",Status="確認済み"};
            int id=Array.IndexOf(Feeds.Sources,provider)*10+slot;
            for(int k=0;k<labels.Length;k++)
                r.Quotas.Add(new Quota{Provider=provider,Label=labels[k],Utc=now,
                    Detail=provider=="Claude Code"?"Claude Code /usage":provider=="Sakana"?"Sakana API":"テスト",
                    ResetUtc=now.AddHours(2+k*24+generation*3).AddMinutes(id),
                    Remaining=(id+generation*7+k*13)%99+1});
            // Dashboard clocks without an offset in pass 0 must be replaced
            // by the precise CLI timestamps in pass 1, independently per slot.
            if(provider=="Grok" && generation==0){
                r.Quotas[0].ResetUtc=DateTime.MinValue;
                r.Quotas[0].GrokResetClock="6/18 14:"+slot.ToString("00");
            }
            return r;
        }
        // Change every number and time, including the non-default 01 login.
        // Verify the actual mouse and keyboard descriptions, not just storage.
        static void AccountWindows(){
            using(var t=new TeamGrid(1)){
                var now=DateTime.UtcNow;
                var snap=new Snapshot{Loaded=DateTime.Now};
                foreach(string ai in Feeds.Sources)snap.Quotas.AddRange(Windows(ai,1,2,now).Quotas);
                t.SetLocal(snap,new List<AccountData>(),new Dictionary<string,string>(),"");
                var hover=(ToolTip)Field(t,"hover");
                for(int pass=0;pass<2;pass++){
                    var readings=new List<PersonalReading>();
                    t.Credits.Clear();
                    for(int n=1;n<=10;n++){
                        int slot=pass==0?n:11-n;
                        foreach(string provider in Feeds.Sources)readings.Add(Windows(provider,slot,pass,now));
                        var d=Sample(slot);
                        d.Used+=pass;d.DayUsed+=pass;
                        string minutes=(slot+pass*12).ToString("00");
                        d.Reset=d.Reset.Replace("11:30","11:"+minutes);
                        d.DayReset=d.DayReset.Replace("9:30","9:"+minutes);
                        t.Credits.Add(new DuetCell{Slot=slot,Value=d,Linked=true});
                    }
                    t.SetPersonal(readings,false);t.Rebuild();
                    t.Size=new Size(1450,t.MeasureHeight(1450,550,false));t.CreateControl();
                    Check((int)Field(t,"visibleAccounts")==9,"all ten accounts visible");
                    Check((int)Field(t,"primaryHeight")>=128,"four Antigravity clocks visible");
                    Check(TeamGrid.ResetStamp(new Quota{Provider="Antigravity",Label="Claude/GPT 週間",Detail="agy usage 公式の残量"})=="未提供",
                        "absent AG clock never copied from Gemini");
                    Check(TeamGrid.ResetStamp(new Quota{Provider="Antigravity",Label="Gemini 週間",Detail="手動入力"})=="未確認",
                        "unknown custom clock not labeled as missing from service");
                    int top=(int)Field(t,"head"),main=(int)Field(t,"primaryHeight");
                    var heights=(int[])Field(t,"heights");
                    for(int slot=1;slot<=10;slot++){
                        int y=top+(slot==1?main/2:main+heights.Skip(2).Take(slot-2).Sum()+heights[slot]/2);
                        int dx=(int)Field(t,"CreditLeft")+15;
                        Run(t,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,dx,y,0));
                        var credit=t.Credits.Single(c=>c.Slot==slot).Value;
                        string tip=hover.GetToolTip(t);
                        Check(tip.Contains(credit.Reset) && tip.Contains(credit.DayReset) &&
                            tip.Contains(DuetCredits.Amount(credit.Limit-credit.Used)) &&
                            tip.Contains(DuetCredits.Amount(credit.DayLimit-credit.DayUsed)),"updated Duet "+slot);
                        foreach(string ai in Feeds.Sources){
                            var r=readings.Single(v=>v.Provider==ai && v.Slot==slot);
                            int x=(int)Run(t,"Step",t.Sources.IndexOf(ai))+10;
                            string found;
                            Check(t.AccountHit(new Point(x,y),out found)==slot && found==ai,"exact cell "+ai+" "+slot);
                            Run(t,"OnMouseClick",new MouseEventArgs(MouseButtons.Left,1,x,y,0));
                            Run(t,"OnMouseMove",new MouseEventArgs(MouseButtons.None,0,x,y,0));
                            string text=hover.GetToolTip(t);
                            Check(text==t.AccessibleDescription && text.Contains("自分 "+slot.ToString("00")) &&
                                text.Contains(ai),"mouse and keyboard "+ai+" "+slot);
                            var lines=text.Split('\n').Where(l=>l.Contains("残り ")).ToArray();
                            Check(lines.Length==r.Quotas.Count,"only this account's windows");
                            foreach(var q in r.Quotas)
                                Check(lines.Any(l=>l.Contains("残り "+q.Percent) && l.Contains(TeamGrid.ResetStamp(q))),
                                    "exact remaining and reset "+ai+" "+slot+" "+q.Label);
                        }
                    }
                    using(var b=new Bitmap(t.Width,t.Height))t.DrawToBitmap(b,t.ClientRectangle);
                    foreach(int period in new[]{1,3,2}){
                        t.period.SelectedIndex=period;
                        foreach(var r in readings){
                            string hint=(string)Run(t,"AccountHint",r.Slot,r.Provider);
                            foreach(var q in r.Quotas){
                                int expected=q.Label.EndsWith("5時間")?1:q.Label=="月間"?3:2;
                                Check(hint.Contains(TeamGrid.ResetStamp(q))==(period==expected),
                                    "filter only own reset "+r.Provider+" "+r.Slot+" "+q.Label);
                            }
                        }
                        using(var b=new Bitmap(t.Width,t.Height))t.DrawToBitmap(b,t.ClientRectangle);
                    }
                    // Keep the pointer on 10 / Sakana while a new snapshot arrives.
                    var active=readings.Single(r=>r.Slot==10 && r.Provider=="Sakana");
                    var shortQ=active.Quotas[0];var weekQ=active.Quotas[1];
                    Check(t.AccessibleDescription.Contains(TeamGrid.ResetStamp(weekQ)) &&
                        !t.AccessibleDescription.Contains(TeamGrid.ResetStamp(shortQ)),"weekly filter excludes short balance and reset");
                    t.period.SelectedIndex=0;
                    shortQ.ResetUtc=now.AddHours(-2);t.Rebuild();
                    Check(!t.AccessibleDescription.Contains("残り "+shortQ.Percent) &&
                        t.AccessibleDescription.Contains("残り "+weekQ.Percent),"expired short window hidden");
                    weekQ.Remaining=99;weekQ.ResetUtc=now.AddDays(6);t.Rebuild();
                    Check(hover.GetToolTip(t)==t.AccessibleDescription && t.AccessibleDescription.Contains("残り 99%") &&
                        t.AccessibleDescription.Contains(TeamGrid.ResetStamp(weekQ)),"stationary pointer follows latest values");
                    active.Quotas.Clear();active.Status="再ログイン";
                    t.SetPersonal(readings,false);
                    t.SetLocal(snap,new List<AccountData>(),new Dictionary<string,string>(),"");
                    Check(!hover.GetToolTip(t).Contains("%") && hover.GetToolTip(t).Contains(active.Status),
                        "no main fallback after expiry");
                    foreach(var r in readings.Where(x=>x.Slot==1)){
                        r.Quotas.Clear();r.Status="再ログイン";
                        string hint=(string)Run(t,"AccountHint",r.Slot,r.Provider);
                        Check(!hint.Contains("%") && hint.Contains(r.Status),"01 login never falls back to desktop "+r.Provider);
                    }
                }
            }
        }
        static void SakanaDates(){
            using(var t=new TeamGrid(1)){
                var now=DateTime.UtcNow;
                var s=new Snapshot{Loaded=DateTime.Now};
                const string source="Sakana API ・ プラン共通の利用枠";
                var shortQ=new Quota{Provider="Sakana",Label="5時間",Remaining=100,Detail=source,Utc=now};
                var week=new Quota{Provider="Sakana",Label="週間",Remaining=100,Detail=source,Utc=now,ResetUtc=now.AddDays(3)};
                s.Quotas.Add(shortQ);s.Quotas.Add(week);
                t.SetLocal(s,new List<AccountData>(),new Dictionary<string,string>(),"");
                t.Size=new Size(980,t.MeasureHeight(980,320,true));t.CreateControl();
                Check((int)Field(t,"primaryHeight")>=80,"space for Sakana acquisition time");
                Check(TeamGrid.ResetStamp(shortQ)=="未提供" && !TeamGrid.MissingOfficialReset(week),"one missing Sakana reset");
                string hint=(string)Run(t,"AccountHint",1,"Sakana");
                Check(hint.Contains("リセット日時は未提供") && hint.Contains("リセット "+TeamGrid.ResetStamp(week)),
                    "01 distinguishes API observation and weekly reset");
                using(var b=new Bitmap(t.Width,t.Height))t.DrawToBitmap(b,t.ClientRectangle);
                t.period.SelectedIndex=1;
                hint=(string)Run(t,"AccountHint",1,"Sakana");
                Check(hint.Contains("未提供") && !hint.Contains("リセット "+TeamGrid.ResetStamp(week)),"no substitution from weekly");
                using(var b=new Bitmap(t.Width,t.Height))t.DrawToBitmap(b,t.ClientRectangle);
                shortQ.SakanaAwaitingStart=true;
                hint=(string)Run(t,"AccountHint",1,"Sakana");
                Check(hint.Contains("初回利用") && !hint.Contains("未提供"),"idle 5h has an explanation");
                var active=new Snapshot{Loaded=DateTime.Now};
                var exact=now.Date.AddDays(1).AddHours(2).AddMinutes(31).AddSeconds(47);
                var activeQ=new Quota{Provider="Sakana",Label="5時間",Remaining=99.999,Detail=source,Utc=now,ResetUtc=exact};
                active.Quotas.Add(activeQ);active.Quotas.Add(week);
                t.SetLocal(active,new List<AccountData>(),new Dictionary<string,string>(),"");
                t.period.SelectedIndex=0;
                hint=(string)Run(t,"AccountHint",1,"Sakana");
                Check(hint.Contains("リセット "+exact.ToLocalTime().ToString("M/d HH:mm:ss",Activity.Iso)) &&
                    hint.Contains("リセット "+TeamGrid.ResetStamp(week)) && !hint.Contains("初回利用") &&
                    hint.Contains(">99.9%") && hint.Contains("<0.1%"),"live 5h and weekly after refresh");
                using(var b=new Bitmap(t.Width,t.Height)){
                    using(var g=Graphics.FromImage(b)){
                        string full=(string)Run(t,"ResetLabel",g,activeQ,98);
                        Check(full.EndsWith(TeamGrid.ResetStamp(activeQ)),"5h second resolution on home");
                        foreach(var span in new[]{80,98,150}){
                            string line=(string)Run(t,"ResetLabel",g,activeQ,span);
                            Check((int)Run(t,"TextWidth",g,line,Field(t,"small"))<=span &&
                                line.Contains(exact.ToLocalTime().ToString("M/d HH:mm",Activity.Iso)),"complete Sakana date fits");
                        }
                    }
                    t.DrawToBitmap(b,t.ClientRectangle);
                }
                foreach(var detail in new[]{"手動入力","Sakana AI Console","JSON","自動共有"})
                    Check(TeamGrid.ResetStamp(new Quota{Provider="Sakana",Detail=detail})=="未確認","non-API reset "+detail);
            }
        }
        static void ClaudeFamilyLabels(int width,float scale){
            using(var t=new TeamGrid(scale)){
                var now=DateTime.UtcNow;
                var snapshot=new Snapshot{Loaded=DateTime.Now};
                var first=Windows("Claude Code",1,0,now);
                var shared=first.Quotas.Last();
                shared.Remaining=100;
                snapshot.Quotas.AddRange(first.Quotas);
                t.SetLocal(snapshot,new List<AccountData>(),new Dictionary<string,string>(),"");
                var extra=Windows("Claude Code",2,0,now);
                extra.Quotas.Last().Remaining=0;
                t.SetPersonal(new List<PersonalReading>{extra},false);
                foreach(bool member in new[]{false,true}){
                    if(member){
                        var person=new MemberUsage{Name="Demo"};
                        person.Cells.Add(new MemberCell{Provider="Claude Code",Quotas=first.Quotas.ToList()});
                        t.SetPeople(new List<MemberUsage>{person},now,false);
                    }
                    int h=t.MeasureHeight(width,member?329:255,width<900);
                    t.Size=new Size((int)(width*scale),(int)(h*scale));t.CreateControl();
                    int col=t.Sources.IndexOf("Claude Code");
                    int span=(int)Run(t,"ColumnEnd",col)-(int)Run(t,"Step",col);
                    int inside=span-(span<118?10:18);
                    Check((int)Field(t,"primaryHeight")>=112 && ((int[])Field(t,"heights"))[2]>=32,"shared model rows");
                    Check((int)Field(t,"CreditLeft")==(int)Run(t,"ColumnEnd",col),"separate Duet hit area");
                    using(var b=new Bitmap(t.Width,t.Height)){
                        using(var g=Graphics.FromImage(b)){
                            string title=(string)Run(t,"FamilyCaption",g,inside);
                            Check(title.Replace(" ","")=="Fable/Mythos","both names in family label");
                            if((int)Run(t,"TextWidth",g,"Fable/Mythos",Field(t,"small"))<=inside)
                                Check((int)Run(t,"TextWidth",g,title,Field(t,"small"))<=inside,"use compact family label when needed");
                            string caption=(string)Run(t,"Caption",member?"Demo":"","Claude Code",true);
                            Check(caption.Contains("Fable / Mythos 共通"),"both model names in personal and member details");
                        }
                        t.DrawToBitmap(b,t.ClientRectangle);
                    }
                }
                var mini=typeof(TeamGrid).GetMethod("MiniTag",BindingFlags.Static|BindingFlags.NonPublic);
                Check(((string)mini.Invoke(null,new object[]{"Fable / Mythos 7日"})).Contains("Fable/Mythos"),"no initials");
                Check(TeamGrid.ReportScope(shared).StartsWith("Fable / Mythos 共通"),"one shared limit");
            }
        }
        // Follow the actual cell boundaries at each scale. The same x coordinate
        // must identify one AI on every personal row and on the shared row.
        static void BuiltInHits(TeamGrid t,MemberUsage member,float scale){
            Func<int,int> px=v=>(int)Math.Round(v*scale);
            int edge=(int)Field(t,"memberWidth");
            int memberY=px((int)Field(t,"SelfBottom")+12);
            int credit=(int)Field(t,"CreditWidth");
            Check((credit>0)==t.Matrix,"Duet belongs only to the personal quota matrix");
            string person=null,opened=null;
            t.Details=(who,key)=>{person=who;opened=key;};
            for(int col=0;col<t.Sources.Count;col++){
                string ai=t.Sources[col];
                int left=(int)Run(t,"Step",col),end=(int)Run(t,"ColumnEnd",col);
                Check(t.PageFor(ai)==0 && (string)Run(t,"LabelFor",col)==ai && left==edge && end>left,
                    "contiguous built-in column "+ai);
                int x=px(Center(t,ai));
                if(t.Matrix){
                    int top=(int)Field(t,"head"),main=(int)Field(t,"primaryHeight");
                    var heights=(int[])Field(t,"heights");
                    Check((int)Field(t,"visibleAccounts")==9,"all demo slots fit vertically");
                    for(int slot=1;slot<=10;slot++){
                        int h=slot==1?main:heights[slot];
                        int y=px(top+h/2);
                        string found;
                        Check(t.AccountHit(new Point(x,y),out found)==slot && found==ai,
                            "account "+slot+" / "+ai);
                        if(ai=="Claude Code")
                            Check(t.AccountHit(new Point(px(end+credit/2),y),out found)==slot && found==TeamGrid.DuetColumn,
                                "own Duet cell "+slot);
                        top+=h;
                    }
                }
                person=opened=null;
                Run(t,"OnMouseClick",new MouseEventArgs(MouseButtons.Left,1,x,memberY,0));
                Check(person==member.Name && opened==ai,"member aligned with "+ai);
                edge=end;
                if(t.Matrix && ai=="Claude Code"){
                    Check((int)Field(t,"CreditLeft")==end,"Duet begins after Claude");
                    person=opened=null;
                    Run(t,"OnMouseClick",new MouseEventArgs(MouseButtons.Left,1,px(end+credit/2),memberY,0));
                    Check(person==null && opened==null,"no member action in personal Duet column");
                    edge+=credit;
                }
            }
            Check(edge==(int)Field(t,"rosterWidth"),"last provider fits before the scroll bar");
        }
        static void WorkColumns(int width,float scale){
            using(var t=new TeamGrid(scale)){
                var now=DateTime.UtcNow;
                var snap=new Snapshot{Loaded=now.ToLocalTime()};
                // Simulate both a recorded work provider and a provider that
                // has never had a conversation. Neither is an AG model group.
                snap.Providers.Add(WorkAi.Copilot);
                snap.Quotas.Add(new Quota{Provider="Antigravity",Label="Gemini 週間",Utc=now,Remaining=81});
                snap.Quotas.Add(new Quota{Provider=WorkAi.Copilot,Label="月間",Utc=now,Remaining=62,Detail="手動入力"});
                t.SetLocal(snap,new List<AccountData>(),new Dictionary<string,string>(),"");
                var member=new MemberUsage{Name="Sample",Updated=now};
                member.Cells.Add(new MemberCell{Provider=WorkAi.Copilot,Conversations=8,Updated=now});
                member.Cells.Add(new MemberCell{Provider=WorkAi.Gemini,Conversations=13,Updated=now});
                t.SetPeople(new List<MemberUsage>{member},now,false);
                Func<int,int> px=v=>(int)Math.Round(v*scale);
                var names=new[]{WorkAi.Copilot,WorkAi.Gemini};
                Check(TeamGrid.HomeName(names[0])=="Copilot" && TeamGrid.HomeName(names[1])=="Gemini","short work labels");
                Check(((MemberCell)Run(t,"Pick","",names[0])).Quotas.Single().Remaining==62 &&
                    !((MemberCell)Run(t,"Pick","",names[1])).Quotas.Any(),"AG does not supply Gemini capacity");
                t.SetPageWidth(width);
                foreach(int metric in new[]{0,1,2,4}){
                    t.Metric=metric;t.Rebuild();
                    var main=metric==2?Feeds.Sources:Feeds.QuotaSources;
                    Check(t.Pages==1 && t.Page==0 && t.Sources.SequenceEqual(main.Concat(names)),
                        "one table for all built-in providers, metric "+metric+" width "+width);
                    int height=t.MeasureHeight(width,430,width<900);
                    t.Size=new Size(px(width),px(height));t.CreateControl();
                    BuiltInHits(t,member,scale);
                    foreach(string ai in names){
                        Check(t.PageFor(ai,snap)==0 && t.Sources.Count(v=>v==ai)==1,"one work column");
                        int col=t.Sources.IndexOf(ai);
                        int x=(int)Run(t,"Step",col),end=(int)Run(t,"ColumnEnd",col);
                        Check(end<=width && end>x+12 && (string)Run(t,"LabelFor",col)==ai,"work column fits");
                        if(ai==WorkAi.Gemini)Check(end==width,"Gemini at right edge of common table");
                        if(t.Matrix){
                            string found;
                            int mainY=px((int)Field(t,"head")+12);
                            Check(t.AccountHit(new Point(px(x+9),mainY),out found)==1 && found==ai,
                                "local account in work column");
                            int slot=0;
                            string edited="";
                            t.EditPersonal=(n,key)=>{slot=n;edited=key;};
                            Run(t,"OnMouseClick",new MouseEventArgs(MouseButtons.Left,1,px(x+9),mainY,0));
                            Check(slot==1 && edited==ai,"edit work meter from main row");
                            Run(t,"OnKeyDown",new KeyEventArgs(Keys.End));
                            Run(t,"OnKeyDown",new KeyEventArgs(Keys.Enter));
                            Check(slot==10 && edited==ai,"edit work meter from tenth row");
                        }
                        if(metric==2){
                            string count=(string)Run(t,"MetricValue",Run(t,"Pick",member.Name,ai));
                            Check(count==(ai==WorkAi.Copilot?"8 件":"13 件"),"member count with no plan or quota");
                        }
                    }
                    using(var pic=new Bitmap(t.Width,t.Height))t.DrawToBitmap(pic,t.ClientRectangle);
                }
                t.SetPageWidth(1800);
                Check(t.Page==0 && t.Pages==1,"wide after compact");
                t.SetPageWidth(752);
                Check(t.Page==0 && t.Pages==1 && (string)Run(t,"LabelFor",8)==WorkAi.Gemini &&
                    (string)Field(t,"focusAI")==WorkAi.Gemini,"focused Gemini retained without changing pages");
                t.HideMembers(true);
                Check(!t.People.Any() && !t.AccessibleDescription.Contains(member.Name),"no masked member");
                snap.Providers.AddRange(Enumerable.Range(1,10).Select(n=>"Custom"+n));
                t.Rebuild();t.Page=t.PageFor("Custom10");t.Rebuild();
                Check(t.Page==2 && (string)Run(t,"LabelFor",0)=="Custom10","custom providers retained");
            }
        }
        [STAThread]
        static int Main(){
            try{
                // Tooltips call Desk.Estimate. Keep the test independent of saved settings.
                typeof(Desk).GetField("config",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,new DeskConfig());
                WorkColumns(740,1);
                WorkColumns(752,1);
                WorkColumns(1100,1.25f);
                WorkColumns(1459,1);
                WorkColumns(1460,1.5f);
                WorkColumns(1940,1);
                AccountWindows();
                ClaudeFamilyLabels(752,1);
                ClaudeFamilyLabels(1027,1);
                ClaudeFamilyLabels(1400,1.5f);
                SakanaDates();
                MuseAccounts(804,255,1,1,true);
                MuseAccounts(804,255,1,10,true);
                MuseAccounts(804,329,1,3,false);
                MuseAccounts(1200,420,1.25f,2,false);
                MuseAccounts(1200,420,1.25f,10,false);
                MuseAccounts(1450,550,1.5f,10,true);
                MuseColumn(804,1);
                MuseColumn(1230,1.25f);
                Test(1011,399,false,1,0,true);
                Test(1011,399,false,1.25f,1,false);
                Test(1011,399,false,1,10,true);
                Test(804,329,true,1,10,false);
                Test(1400,482,false,1.5f,10,true);
                Console.WriteLine("Duet grid: "+checks+" passed");
                return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
