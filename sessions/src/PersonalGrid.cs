using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed partial class TeamGrid
    {
        internal Action<int,string> EditPersonal;
        internal Action<int> EditDuet;
        internal List<DuetCell> Credits=new List<DuetCell>();
        // Keep this separate from Sources: it is neither a provider nor a shared metric.
        internal const string DuetColumn="\u001eDuet";
        internal List<PersonalReading> Personal=new List<PersonalReading>();
        internal bool Matrix{get{return Metric<2 && !Masked;}}
        internal int PersonalCount{get{return 1+Enumerable.Range(2,9).Count(Occupied);}}
        DuetCell Credit(int slot){return Masked?null:Credits.FirstOrDefault(c=>c.Slot==slot && c.Linked);}
        bool Occupied(int slot){return slot==1 || Personal.Any(p=>p.Slot==slot) || Credit(slot)!=null;}
        bool ShowPcCredit{get{return !Masked && last!=null && last.ShowDuet && Credit(1)==null && Account(1,"Claude Code")==null;}}
        int accountOver,accountFocus=1,accountRow,primaryHeight;
        readonly VScrollBar ownScroll=new VScrollBar{Visible=false,TabStop=false,AccessibleName="自分の追加アカウントをスクロール"};
        internal bool MuseLinked;
        int visibleAccounts=9;
        int FirstExtra{get{return 2+ownScroll.Value;}}
        int ExtraTop{get{return head+primaryHeight+duetHeight;}}
        readonly int[] heights=new int[11];
        internal void FocusMuse(int slot){
            if(!Matrix || slot<1 || slot>10)return;
            focusName="";focusAI="Muse";accountFocus=slot;
            if(visibleAccounts>0)RevealAccount(slot);
            Invalidate();
        }
        void RevealAccount(int slot){
            if(slot<=1)ownScroll.Value=0;
            else if(slot<FirstExtra)ownScroll.Value=slot-2;
            else if(slot>=FirstExtra+visibleAccounts)ownScroll.Value=slot-visibleAccounts-1;
        }
        int CreditTop{get{return Matrix?head+primaryHeight:CardsBottom;}}
        bool CreditHit(int y){return duetHeight>0 && ShowPcCredit && y>=CreditTop && y<CreditTop+duetHeight;}
        bool accountError;
        internal void SetPersonal(List<PersonalReading> values,bool failed){
            Personal=Masked?new List<PersonalReading>():values;
            accountError=!Masked && failed;
            if(Masked){Credits=new List<DuetCell>();accountFocus=1;ForgetHover();}
        }
        internal int NextSlot(){
            for(int i=2;i<=PersonalBook.Max;i++)if(!Occupied(i))return i;
            return 0;
        }
        bool OwnColumn(string ai){
            return ai=="" || (ai==DuetColumn && Matrix) || mine.ContainsKey(ai) || Personal.Any(p=>p.Provider==ai);
        }
        PersonalReading Account(int slot,string ai){
            return Personal.FirstOrDefault(p=>p.Slot==slot && p.Provider==ai);
        }
        string RowTitle(int slot){
            if(slot==1)return "メイン";
            var item=Personal.FirstOrDefault(p=>p.Slot==slot);
            if(item==null)return Credit(slot)!=null?"自分 "+slot.ToString("00"):accountError?"読取エラー":"未登録";
            return String.IsNullOrEmpty(item.Name)?"自分 "+slot.ToString("00"):item.Name;
        }
        void OpenAccount(int slot,string ai){
            if(!Matrix || slot<1 || slot>10 || !OwnColumn(ai))return;
            ForgetHover();
            if(ai==DuetColumn){if(EditDuet!=null)EditDuet(slot);return;}
            if(EditPersonal!=null)EditPersonal(slot,ai);
        }
        bool LoginCell(int slot,string ai){
            if(!Matrix || String.IsNullOrEmpty(ai) || !OwnColumn(ai))return false;
            if(ai==DuetColumn || ai=="Muse" || WorkAi.Known(ai) || slot>1 || Account(1,ai)!=null)return true;
            var c=Pick("",ai);
            return Feeds.Sources.Contains(ai) && (c==null || !c.Quotas.Any(q=>q.Fresh(DateTime.UtcNow)));
        }
        // Use the same source, freshness, period and shared-model rules for
        // the painted cell, keyboard description and pointer details.
        List<Quota> AccountLimits(string ai,List<Quota> all,DateTime now){
            return DisplayMeters(all.Where(q=>q.Provider==ai && q.Fresh(now) && Match(q)));
        }
        string AccountHint(int slot,string ai){
            if(!Matrix)return "";
            if(ai==DuetColumn)return CreditHint(slot,DateTime.UtcNow);
            if(!OwnColumn(ai))return "メンバーだけが使っている AI です。";
            if(slot==1 && ai=="Muse")return Caption("",ai,true);
            if(slot==1 && !LoginCell(slot,ai))return ai==""?"01  メインの全利用枠とリセット時刻を確認":Caption("",ai,true);
            var r=Account(slot,ai);
            string prefix="自分 "+slot.ToString("00")+"  /  "+RowTitle(slot)+(ai==""?"":"  /  "+ai);
            if(r!=null){
                string plan=MeterPlan(r.Quotas.Where(q=>q.Provider==ai),DateTime.UtcNow);
                if(plan!="")prefix+="\nプラン "+plan;
            }
            if(ai=="Muse"){
                if(r==null)return prefix+"\n＋ ログインで、この行専用の Muse アカウントをつなぎます。";
                var q=r.Quotas.FirstOrDefault(v=>v.LocalMeter && v.Fresh(DateTime.UtcNow));
                if(q!=null)prefix+="\n"+(PreviousMuse(q)?"前回の記録　":"")+q.DisplayLabel+"　残り "+q.Percent+
                    "　使用 "+Percent(q,true)+"　"+TokenBalance(q)+"\nリセット "+ResetStamp(q)+"　取得 "+Time(q.Utc);
                return prefix+"\n"+r.Status+"\nクリックして再ログイン・連携解除";
            }
            if(WorkAi.Known(ai)){
                var local=slot==1?Pick("",ai):null;
                var all=r!=null?r.Quotas:local==null?new List<Quota>():local.Quotas;
                var list=AccountLimits(ai,all,DateTime.UtcNow).Select(v=>v.DisplayLabel+"   残り "+Percent(v,false)+
                    "   リセット "+ResetStamp(v)+"   "+Time(v.Utc)+" 確認   "+v.Detail).ToArray();
                return prefix+"\n"+(list.Length==0?"表示できる残量はありません。":String.Join("\n",list))+
                    "\nクリックで公式画面の数値を登録、または残量ファイルを設定。組織の集計とは別です。";
            }
            if(r==null)return prefix+"\nクリックしてログイン。ブラウザーで追加先を確認します。";
            if(slot==1)prefix+="\nこのログインは残量・使用率の表示用です。詳細・作業・共有はメインの接続を使います。";
            var now=DateTime.UtcNow;
            var limits=AccountLimits(ai,r.Quotas,now);
            var lines=new List<string>();
            foreach(var q in limits.OrderBy(OrderInCell)){
                string reset=q.SakanaAwaitingStart?"初回利用から5時間後にリセット。利用後に日時を自動表示します。":
                    MissingOfficialReset(q)?"リセット "+ResetStamp(q):
                    q.ResetUtc==DateTime.MinValue && q.GrokResetClock==""?"リセット時刻は未確認":"リセット "+ResetStamp(q);
                lines.Add(ReportScope(q)+"   残り "+Percent(q,false)+"   使用 "+Percent(q,true)+"   "+reset+
                    "   "+Time(q.Utc)+" 観測   "+(q.GrokResetClock!=""?"Grok Build /usage":q.Detail)+(q.WeeklyOnly?"   5時間枠は対象外です。":""));
            }
            if(lines.Count==0 && r.Quotas.Count>0){
                var fresh=r.Quotas.Where(q=>q.Provider==ai && q.Fresh(now));
                var weekly=ai=="Codex" && period.SelectedIndex==1?CodexWindows(fresh)[1]:null;
                lines.Add(weekly!=null?"5時間枠 "+CodexShortStatus(weekly):fresh.Any()?"対象の利用枠なし":"期限切れ");
            }
            return prefix+"\n"+r.Status+(lines.Count==0?"":"\n"+String.Join("\n",lines))+"\nクリックして登録を編集";
        }
        int MeasureAccounts(int width,int budget,bool tight){
            bool solo=shown.Count==0;
            head=tight?29:35;
            duetHeight=ShowPcCredit?(tight?25:40):0;
            foot=solo && (Failed || LowOnly)?20:0;
            int reserve=solo?0:41;
            int room=budget-head-duetHeight-foot-reserve-3;
            bool onlyMain=PersonalCount==1;
            int target=onlyMain?100:81;
            int maxRow=onlyMain?23:tight?24:33;
            accountRow=Math.Max(17,Math.Min(maxRow,Math.Max(Math.Min(22,room/12),(room-target)/9)));
            // Four lines are needed for the two Codex periods and reset times.
            var primary=Account(1,"Codex");
            var local=Pick("","Codex");
            var windows=primary!=null?primary.Quotas:local!=null?local.Quotas:null;
            bool dual=windows!=null && period.SelectedIndex==0 && CodexWindows(windows).Any(q=>q!=null);
            int minimum=dual?64:18;
            var muse=Pick("","Muse");
            if(muse!=null && muse.Quotas.Any(q=>q.LocalMeter && Match(q) && q.Fresh(DateTime.UtcNow)))
                minimum=Math.Max(minimum,64);
            // Four Antigravity meters each need their own caption and clock.
            // Reserve two lines per meter, keeping a selectable extra row.
            var ag=Account(1,"Antigravity");
            var agDefault=Pick("","Antigravity");
            var buckets=ag!=null?ag.Quotas:agDefault!=null?agDefault.Quotas:null;
            if(buckets!=null && room>=160){
                int count=AccountLimits("Antigravity",buckets,DateTime.UtcNow).Count;
                if(count>=2 && count<=4)minimum=Math.Max(minimum,32*count);
            }
            var sk=Account(1,"Sakana");
            var skLocal=Pick("","Sakana");
            var skWindows=sk!=null?sk.Quotas:skLocal!=null?skLocal.Quotas:null;
            if(skWindows!=null && room>=112){
                var meters=AccountLimits("Sakana",skWindows,DateTime.UtcNow);
                if(meters.Count>0 && meters.Count<=2 && meters.All(q=>q.SakanaApi))
                    minimum=Math.Max(minimum,32*meters.Count+16);
            }
            if(Credit(1)!=null && room>=122)minimum=Math.Max(minimum,90);
            var claude=Account(1,"Claude Code");
            var localClaude=Pick("","Claude Code");
            var observations=claude!=null?claude.Quotas:localClaude==null?null:localClaude.Quotas;
            if(observations!=null){
                var values=AccountLimits("Claude Code",observations,DateTime.UtcNow);
                if(values.Any(SharedFamily)){
                    int need=values.Sum(q=>SharedFamily(q)?48:32);
                    minimum=Math.Max(minimum,Math.Min(need,room-17));
                }
            }
            accountRow=Math.Max(17,Math.Min(accountRow,(room-minimum)/9));
            // Keep reset times on their own line. Grow just the linked rows on
            // short displays. Scroll the extra accounts only if they cannot fit.
            int oldCount=visibleAccounts,extras=0;
            visibleAccounts=9;
            bool[] web=new bool[11],family=new bool[11];
            foreach(var r in Personal)
                if(r.Slot>=2 && r.Slot<=10){
                    if(r.Provider=="Muse" && r.Kind=="login")web[r.Slot]=true;
                    if(r.Provider=="Claude Code" && r.Quotas.Any(q=>SharedFamily(q) && Match(q)))family[r.Slot]=true;
                }
            int linked=Enumerable.Range(2,9).Count(i=>web[i] || family[i]),webHeight=32;
            if(linked>0){
                minimum=Math.Max(minimum,64);
                int space=room-minimum;
                if(space<linked*32+(9-linked)*17){
                    visibleAccounts=Math.Max(1,space/32);
                    accountRow=32;
                }else if(linked<9 && space>=linked*48+(9-linked)*24){
                    // Prioritize a third line for the per-account observation
                    // time without hiding another row or shrinking a click target.
                    webHeight=48;
                    accountRow=Math.Min(48,(space-linked*webHeight)/(9-linked));
                }else if(linked<9 && space<9*32)accountRow=(space-linked*32)/(9-linked);
                else accountRow=Math.Min(48,space/9);
            }else visibleAccounts=Math.Max(1,Math.Min(9,(room-minimum)/accountRow));
            for(int i=2;i<=10;i++){
                heights[i]=web[i]?Math.Max(webHeight,accountRow):family[i]?Math.Max(32,accountRow):accountRow;
                if(i<=visibleAccounts+1)extras+=heights[i];
            }
            primaryHeight=Math.Max(minimum,Math.Min(114,room-extras));
            ownScroll.Visible=visibleAccounts<9;
            ownScroll.Maximum=8;ownScroll.LargeChange=visibleAccounts;ownScroll.SmallChange=1;
            ownScroll.Value=Math.Min(ownScroll.Value,9-visibleAccounts);
            if(oldCount!=visibleAccounts && focusName=="")RevealAccount(accountFocus);
            ownScroll.SetBounds(D(width-18),D(ExtraTop),D(18),D(extras));
            int fixedHeight=ExtraTop+extras+3;
            int members=solo?0:Math.Min(shown.Count,Math.Max(1,(budget-fixedHeight)/41));
            row=members==0?44:Math.Max(41,Math.Min(49,(budget-fixedHeight)/members));
            slots=members+1;extra=fixedHeight-head-row;
            bool overflow=shown.Count>members;
            rosterWidth=width-(overflow || visibleAccounts<9?18:0);
            scroll.Visible=overflow;scroll.LargeChange=Math.Max(1,members);scroll.SmallChange=1;
            scroll.Maximum=Math.Max(0,shown.Count-1);
            scroll.Value=Math.Min(scroll.Value,Math.Max(0,shown.Count-members));
            scroll.SetBounds(D(width-18),D(SelfBottom),D(18),D(members*row));
            bodyY=head;estimateHeight=0;ownHeight=primaryHeight;limitHeight=0;
            period.Visible=true;
            int ph=(int)Math.Ceiling(period.PreferredHeight/factor);
            int selectLeft=memberWidth<105?5:37;
            period.SetBounds(D(selectLeft),D(Math.Max(1,(head-ph)/2)),D(memberWidth-selectLeft-6),period.PreferredHeight);
            return BodyEnd+foot;
        }
        internal int AccountHit(Point p,out string ai){
            ai="";
            if(!Matrix)return 0;
            int x=(int)(p.X/factor),y=(int)(p.Y/factor);
            if(x<0 || x>=rosterWidth || y<head || y>=SelfBottom-3 || accountRow==0 || CreditHit(y))return 0;
            if(x>=memberWidth){
                if(CreditColumnHit(x))ai=DuetColumn;
                else for(int i=0;i<ColumnsPerPage;i++)if(x>=Step(i) && x<ColumnEnd(i)){ai=LabelFor(i);break;}
                if(ai=="" || !OwnColumn(ai))return 0;
            }
            if(y<head+primaryHeight)return 1;
            int bottom=ExtraTop;
            for(int i=FirstExtra;i<FirstExtra+visibleAccounts;i++){
                bottom+=heights[i];
                if(y<bottom)return i;
            }
            return 0;
        }
        bool AccountKeys(KeyEventArgs e){
            var columns=new List<string>(Sources);
            int owner=Sources.IndexOf("Claude Code");
            if(owner>=0 && focusName=="")columns.Insert(owner+1,DuetColumn);
            int c=focusAI==""?columns.IndexOf(LabelFor(0)):columns.IndexOf(focusAI);
            int r=focusName==""?accountFocus:10+shown.FindIndex(p=>p.Name==focusName)+1;
            switch(e.KeyCode){
                case Keys.Left:c--;break;
                case Keys.Right:if(focusAI!="")c++;break;
                case Keys.Up:r--;break;
                case Keys.Down:r++;break;
                case Keys.Home:r=1;break;
                case Keys.End:r=10;break;
                case Keys.Space:
                    if(focusName=="" && (accountFocus>1 || focusAI==DuetColumn)){OpenCell();e.Handled=true;return true;}
                    return false;
                default:return false;
            }
            e.SuppressKeyPress=true;ForgetHover();
            r=Math.Max(1,Math.Min(10+shown.Count,r));c=Math.Max(0,Math.Min(c,columns.Count-1));
            if(c>=columns.Count)return true;
            int peer=r-10;
            if(peer>0 && peer<=scroll.Value)scroll.Value=peer-1;
            if(peer>scroll.Value+slots-1)scroll.Value=peer-slots+1;
            accountFocus=peer>0?1:r;
            if(peer<=0)RevealAccount(accountFocus);
            focusName=peer>0?shown[peer-1].Name:"";focusAI=columns[c];
            if(peer>0 && focusAI==DuetColumn)focusAI="Claude Code";
            Page=(focusAI==DuetColumn?owner:Sources.IndexOf(focusAI))/ColumnsPerPage;
            if(Changed!=null)Changed();Describe();Invalidate();return true;
        }
        static string AccountTag(Quota q){
            string s=ReportScope(q);
            if(q.Provider=="Codex")return s;
            if(q.Provider=="Claude Code"){
                if(s=="Opus（全モデル共通 7日）")return "Opus 全体7日";
                if(s.StartsWith(Family+" 共通") || s.StartsWith("Fable/Mythos"))return Family+" "+PeriodOf(q);
            }
            return Short(s.Replace("プラン枠  /  ","").Replace("セッション ",""));
        }
        // Small widths use explicit tags, never the position alone, to identify periods.
        static string MiniTag(string name){
            return name.Replace(Family,"Fable/Mythos").Replace("Opus 全体7日","Opus 共通").Replace("週間","週")
                .Replace("5時間","5h").Replace("5h枠","5h").Replace("週枠","週").Replace("月間","月").Replace("Gem ","G ").Replace(" 7日","週").Replace(" 5h","5h");
        }
        static int OrderInCell(Quota q){
            string t=Scope(q);
            if(q.Provider=="Claude Code" && (t=="全モデル 7日" || ModelOf(q)=="Opus"))return -1;
            int group=t.StartsWith("Claude/GPT ")?3:0;
            return group+(Fits(t,1)?0:Fits(t,2)?1:2);
        }
        // Give both model names a full line when the shared label and value
        // cannot fit together. A +N indicator only competes with the second line.
        string FamilyCaption(Graphics g,int width){
            return TextWidth(g,Family,small)<=width?Family:"Fable/Mythos";
        }
        void FamilyGauge(Graphics g,Quota q,int x,int y,int w,int h,int marker=0){
            string amount=Percent(q,Metric==1),periodName=PeriodOf(q);
            int vw=TextWidth(g,amount,skyline)+1;
            string caption=FamilyCaption(g,w);
            TextAt(g,caption,small,muted,x,y,w,16);
            int right=x+w-marker;
            int th=h>=36?h-20:h-16;
            int space=right-x-vw-2;
            if(periodName=="7日" && TextWidth(g,"週間",small)<=space)periodName="週間";
            TextAt(g,periodName,small,muted,x,y+16,space,th);
            TextAt(g,amount,skyline,StateTone(q,true),right-vw,y+16,vw,th,true);
            if(h>=36)Bar(g,x,y+h-4,w,3,q,true);
        }
        void AccountGauge(Graphics g,Quota q,int x,int y,int w,int h,bool showBar){
            int bar=showBar && h>=20?3:0;
            var tone=StateTone(q,true);
            string name=AccountTag(q), value=Percent(q,Metric==1);
            int vw=TextWidth(g,value,skyline)+1;
            if(SharedFamily(q) && h>=32 && TextWidth(g,name,small)+vw+4>w){
                FamilyGauge(g,q,x,y,w,h);
                return;
            }
            if(TextWidth(g,name,small)+vw+4>w)name=MiniTag(name);
            if(name=="Opus 共通" && TextWidth(g,name,small)+vw+4>w)name="Opus 週";
            int tw=TextWidth(g,name,small);
            int track=w-tw-vw-13;
            if(!showBar && track>=22){
                Bar(g,x+tw+6,y+(h-4)/2,track,4,q,true);
                bar=0;
            }
            int textHeight=Math.Max(16,h-bar);
            TextAt(g,name,small,muted,x,y,w-vw-2,textHeight);
            TextAt(g,value,skyline,tone,x+w-vw,y,vw,textHeight,true);
            if(bar>0)Bar(g,x,y+h-bar-1,w,bar,q,true);
        }
        // Keep the two account-wide windows together. Model-specific buckets
        // are never substituted for an absent account-wide limit.
        internal static Quota[] CodexWindows(IEnumerable<Quota> limits){
            var pair=new Quota[2];
            foreach(var q in limits){
                if(q.Provider!="Codex")continue;
                string tag=q.DisplayLabel;
                int i=tag=="5時間枠"?0:tag=="週間枠"?1:-1;
                if(i>=0 && (pair[i]==null || q.Utc>pair[i].Utc))pair[i]=q;
            }
            return pair;
        }
        internal static string CodexShortStatus(Quota weekly){
            return weekly!=null && weekly.WeeklyOnly?"対象外":"未取得";
        }
        internal static bool MissingOfficialReset(Quota q){
            return q.ResetUtc==DateTime.MinValue && (q.SakanaApi ||
                (q.Provider=="Antigravity" && q.Detail=="agy usage 公式の残量"));
        }
        internal static string ResetStamp(Quota q){
            if(q.ResetUtc!=DateTime.MinValue)return q.ResetLocal;
            if(q.SakanaAwaitingStart)return "初回利用で開始";
            if(q.Provider=="Grok" && q.GrokResetClock!="")return q.GrokResetClock+" 時差不明";
            if(MissingOfficialReset(q))return "未提供";
            // A date on its own does not mean midnight. Keep the local calendar day.
            if(q.Provider=="Muse" && q.MuseResetDate!=DateTime.MinValue)return q.MuseResetDate.ToString("M/d",Activity.Iso);
            return "未確認";
        }
        internal static string TokenBalance(Quota q){
            return q.LocalMeter && !String.IsNullOrEmpty(q.MuseTokens)?"残り"+q.MuseTokens+"トークン":"";
        }
        string ResetLabel(Graphics g,Quota q,int w){
            string time=ResetStamp(q);
            if(q.SakanaAwaitingStart)return TextWidth(g,time,small)<=w?time:"開始待ち";
            // Show the exact second when there is room. The full timestamp
            // remains in the account details even on a narrow screen.
            if(q.SakanaApi && q.Label=="5時間" && q.ResetUtc!=DateTime.MinValue && TextWidth(g,time,small)>w)
                time=q.ResetUtc.ToLocalTime().ToString("M/d HH:mm",Activity.Iso);
            string text="リセット "+time;
            if(TextWidth(g,text,small)>w)text="次回 "+time;
            if(TextWidth(g,text,small)>w)text="次 "+time;
            if(TextWidth(g,text,small)>w)text=time;
            if(q.GrokResetClock!="" && TextWidth(g,text,small)>w)text="公式 "+q.GrokResetClock;
            return text;
        }
        void ResetLine(Graphics g,Quota q,int x,int y,int w){
            string text=ResetLabel(g,q,w);
            TextAt(g,text,TextWidth(g,text,small)<=w?small:condensed,muted,x,y,w,16);
        }
        internal static bool PreviousMuse(Quota q){
            return q.LocalMeter && (q.Detail??"").StartsWith("前回 ",StringComparison.Ordinal);
        }
        void MuseBand(Graphics g,Quota q,int x,int y,int w,int h){
            string tokens=TokenBalance(q);
            int lines=tokens.Length==0?2:3;
            int meter=Math.Min(28,h-lines*16);
            int top=y+(h-meter-lines*16)/2;
            AccountGauge(g,q,x,top,w,meter,true);
            top+=meter;
            if(tokens.Length>0){
                if(TextWidth(g,tokens,small)>w)tokens=q.MuseTokens+"トークン";
                if(TextWidth(g,tokens,small)>w)tokens="残り"+q.MuseTokens;
                TextAt(g,tokens,small,ink,x,top,w,16);
                top+=16;
            }
            ResetLine(g,q,x,top,w);
            string stamp=(PreviousMuse(q)?"前回 ":"取得 ")+q.Utc.ToLocalTime().ToString("HH:mm",Activity.Iso);
            if(q.ResetUtc!=DateTime.MinValue && TextWidth(g,"Web "+stamp,small)<=w)stamp="Web "+stamp;
            TextAt(g,stamp,small,PreviousMuse(q)?amber:muted,x,top+16,w,16);
        }
        void MuseExtra(Graphics g,Quota q,int x,int y,int w,int h){
            bool prior=PreviousMuse(q);
            string pct=Percent(q,Metric==1);
            int amount=TextWidth(g,pct,skyline)+1;
            bool stamp=h>=48;
            int top=y+(h-(stamp?48:32))/2;
            string prefix=prior && !stamp?"前回 ":"";
            string label=prefix+TokenBalance(q);
            if(TextWidth(g,label,small)+amount+3>w)label=prefix+q.MuseTokens;
            if(String.IsNullOrWhiteSpace(label) || TextWidth(g,label,small)+amount+3>w)label=prefix==""?"週間":"前回";
            TextAt(g,label,small,prefix!=""?amber:ink,x,top,w-amount-2,16);
            TextAt(g,pct,skyline,StateTone(q,true),x+w-amount,top,amount,16,true);
            ResetLine(g,q,x,top+16,w);
            if(stamp)TextAt(g,(prior?"前回 ":"取得 ")+q.Utc.ToLocalTime().ToString("HH:mm",Activity.Iso),
                small,prior?amber:muted,x,top+32,w,16);
        }
        void AccountBand(Graphics g,Quota q,string label,int x,int y,int w,int h,string missing="未取得"){
            if(q==null){
                TextAt(g,TextWidth(g,label,small)>w-39?MiniTag(label):label,small,muted,x,y,w-39,h);
                TextAt(g,missing,small,muted,x+w-39,y,39,h,true);
                return;
            }
            if(SharedFamily(q) && h>=32 && TextWidth(g,AccountTag(q),small)+TextWidth(g,Percent(q,Metric==1),skyline)+5>w){
                if(h<48){FamilyGauge(g,q,x,y,w,h);return;}
                int blockHeight=Math.Min(h,60);
                int top=y+(h-blockHeight)/2;
                FamilyGauge(g,q,x,top,w,blockHeight-16);
                ResetLine(g,q,x,top+blockHeight-16,w);
                return;
            }
            int block=Math.Min(h,46);
            y+=(h-block)/2;
            int meter=block-16;
            AccountGauge(g,q,x,y,w,meter,meter>=22);
            ResetLine(g,q,x,y+meter,w);
        }
        bool CodexCell(Graphics g,List<Quota> limits,bool main,int x,int y,int w,int h){
            var pair=CodexWindows(limits);
            int known=pair.Count(q=>q!=null);
            if(known==0)return false;
            if(main && period.SelectedIndex==0 && h>=64){
                int half=h/2;
                AccountBand(g,pair[0],"5時間枠",x,y,w,half,CodexShortStatus(pair[1]));
                AccountBand(g,pair[1],"週間枠",x,y+half,w,h-half);
                return true;
            }
            if(main && limits.Count==1 && h>=32){
                var q=limits[0];
                AccountBand(g,q,q.DisplayLabel,x,y,w,h);
                return true;
            }
            // Extra accounts stay compact. The hover/keyboard details expose
            // both full reset timestamps, even when the row has only one line.
            if(!main && known==2 && limits.Count==2){
                string left="5h "+Percent(pair[0],Metric==1),right="週 "+Percent(pair[1],Metric==1);
                int lw=TextWidth(g,left,small),rw=TextWidth(g,right,small);
                if(lw+rw+3>w){
                    left=left.Replace(" ","");right=right.Replace(" ","");
                    lw=TextWidth(g,left,small);rw=TextWidth(g,right,small);
                }
                if(lw+rw+3>w){
                    if(h<32 || Math.Max(lw,rw)>w)return false;
                    TextAt(g,left,small,StateTone(pair[0],true),x,y,w,h/2);
                    TextAt(g,right,small,StateTone(pair[1],true),x,y+h/2,w,h/2);
                    return true;
                }
                TextAt(g,left,small,StateTone(pair[0],true),x,y,lw,h);
                TextAt(g,right,small,StateTone(pair[1],true),x+w-rw,y,rw,h,true);
                return true;
            }
            return false;
        }
        void AccountCell(Graphics g,int slot,string ai,int x,int y,int w,int h,DateTime now){
            int pad=w<72?2:w<90?3:w<118?5:9;int pos=x+pad,span=w-pad*2;
            bool main=slot==1;
            var src=Account(slot,ai);
            var c=main?Pick("",ai):null;
            bool hot=accountOver==slot && pointAI==ai;
            if(!OwnColumn(ai)){
                TextAt(g,"—",small,muted,x+w/2-6,y,18,h);return;
            }
            if(!main && src==null){
                string hint=ai=="Muse"?"＋ ログイン":hot?"＋ 追加":"＋";
                if(TextWidth(g,hint,skyline)>w-2)hint="＋";
                int tw=TextWidth(g,hint,skyline);
                TextAt(g,hint,skyline,hot || ai=="Muse"?indigo:Color.FromArgb(191,199,219),x+(w-tw)/2,y,tw+2,h);
                return;
            }
            var all=src!=null?src.Quotas:c==null?new List<Quota>():c.Quotas;
            var limits=AccountLimits(ai,all,now);
            if(limits.Count==0){
                if(ai=="Codex" && period.SelectedIndex==1){
                    var weekly=CodexWindows(all.Where(q=>q.Fresh(now)))[1];
                    if(weekly!=null){
                        AccountBand(g,null,"5時間枠",pos,y,span,h,CodexShortStatus(weekly));
                        return;
                    }
                }
                if(main && src==null && ai=="Sakana" && last!=null){
                    var old=SakanaLink.Recent(last.SakanaLast,now).Where(Match).OrderBy(q=>q.Remaining).FirstOrDefault();
                    if(old!=null){
                        TextAt(g,"前回 "+AccountTag(old)+" "+Percent(old,Metric==1),small,muted,pos,y,span,h>=38?h-18:h);
                        if(h>=38)TextAt(g,"現在は未確認",small,muted,pos,y+h/2,span,18);
                        return;
                    }
                }
                if(WorkAi.Known(ai) && !all.Any(q=>q.Fresh(now))){
                    string info=src==null?"未確認":src.Status=="期限切れ"?"期限切れ":src.Status=="確認中"?"確認中":"取得元を確認";
                    if(main && h>=36){
                        TextAt(g,info,small,muted,pos,y+h/2-18,span,18);
                        TextAt(g,src==null?(span<80?"＋ 登録":"＋ 残量を登録"):(span<64?"更新":"残量を更新"),skyline,indigo,pos,y+h/2,span,18);
                    }else TextAt(g,info,small,muted,pos,y,span,h);
                    return;
                }
                if(main && ai=="Muse" && !all.Any(q=>q.Fresh(now))){
                    if(h>=34)TextAt(g,"未取得",small,muted,pos,y+h/2-17,span,17);
                    TextAt(g,MuseLinked?"連携を確認":"＋ ログイン",skyline,indigo,pos,h>=34?y+h/2:y,span,h>=34?17:h);
                    return;
                }
                if(!UsageSchedule.Continuous && !all.Any(q=>q.Fresh(now)) &&
                    ((main && src==null && Feeds.Sources.Contains(ai)) || (src!=null && src.Status=="期限切れ"))){
                    TextAt(g,"更新で確認",small,muted,pos,y,span,h);
                    return;
                }
                string caption=all.Any(q=>q.Fresh(now))?"対象外":src==null?Feeds.Sources.Contains(ai)?"＋ ログイン":"未取得":src.Status=="確認中"?"確認中":
                    src.Status=="期限切れ"?"期限切れ":(src.Status??"").Contains("待って")?"記録待ち":(src.Status??"").Contains("ログイン")?"再ログイン":"要確認";
                TextAt(g,caption,small,caption=="要確認"?amber:muted,pos,y,span,h);
                return;
            }
            if(ai=="Muse" && limits.Count==1 && limits[0].LocalMeter && h>=32){
                if(h>=64)MuseBand(g,limits[0],pos,y,span,h);
                else MuseExtra(g,limits[0],pos,y,span,h);
                return;
            }
            if(ai=="Codex" && main && CodexCell(g,limits,true,pos,y,span,h))return;
            if(ai=="Claude Code" && limits.Any(SharedFamily) && (main || limits.Count==1)){
                int shared=limits.Count(SharedFamily);
                int baseHeight=(h-16*shared)/limits.Count;
                if(baseHeight>=32){
                    foreach(var q in limits.OrderBy(OrderInCell)){
                        int part=baseHeight+(SharedFamily(q)?16:0);
                        AccountBand(g,q,q.DisplayLabel,pos,y,span,part);
                        y+=part;
                    }
                    return;
                }
                if(limits.Count==1 && h>=32){FamilyGauge(g,limits[0],pos,y,span,h);return;}
            }
            if(main && limits.Count==1 && limits[0].GrokResetClock!="" && h>=32){
                var q=limits[0];
                if(h>=48){
                    int meter=Math.Min(30,h-32),top=y+(h-meter-32)/2;
                    AccountGauge(g,q,pos,top,span,meter,meter>=22);
                    string label="リセット "+q.GrokResetClock;
                    if(TextWidth(g,label,small)+4>span)label="次 "+q.GrokResetClock;
                    if(TextWidth(g,label,small)+4>span)label=q.GrokResetClock;
                    TextAt(g,label,small,muted,pos,top+meter,span,16);
                    string zone=TextWidth(g,"公式表示・時差不明",small)+4<=span?"公式表示・時差不明":"時差不明";
                    TextAt(g,zone,small,muted,pos,top+meter+16,span,16);
                }else AccountBand(g,q,q.DisplayLabel,pos,y,span,h);
                return;
            }
            // A single API observation can carry two independent reset times.
            // Only show a shared acquisition time for a single response.
            if(main && ai=="Sakana" && h>=32*limits.Count && limits.All(q=>q.SakanaApi)){
                bool stamp=h>=32*limits.Count+16 && limits.All(q=>q.Utc==limits[0].Utc);
                int band=(h-(stamp?16:0))/limits.Count;
                foreach(var q in limits.OrderBy(OrderInCell)){
                    AccountBand(g,q,q.DisplayLabel,pos,y,span,band);
                    y+=band;
                }
                if(stamp)TextAt(g,"取得 "+Time(limits[0].Utc),small,muted,pos,y,span,16);
                return;
            }
            // A single unlabeled date under several balances looked like the
            // reset for every window. Only pair a date with its own reading.
            if(h>=32*limits.Count && (!main || limits.Count>1)){
                int band=h/limits.Count;
                foreach(var q in limits.OrderBy(OrderInCell)){
                    AccountBand(g,q,q.DisplayLabel,pos,y,span,band);
                    y+=band;
                }
                return;
            }
            if(!main && limits.Count==2 && h>=32 && limits.All(q=>q.ResetUtc!=DateTime.MinValue)){
                // Two compact lines fit on wider displays. Never trim a date
                // or drop the window label to make the figures fit.
                int clock=limits.Max(q=>TextWidth(g,ResetStamp(q),small));
                int meter=span-clock-5;
                if(limits.All(q=>TextWidth(g,MiniTag(AccountTag(q)),small)+TextWidth(g,Percent(q,Metric==1),skyline)+5<=meter)){
                    y+=(h-32)/2;
                    foreach(var q in limits.OrderBy(OrderInCell)){
                        AccountGauge(g,q,pos,y,meter,16,false);
                        TextAt(g,ResetStamp(q),small,muted,pos+span-clock,y,clock,16,true);
                        y+=16;
                    }
                    return;
                }
            }
            if(ai=="Codex" && !main && CodexCell(g,limits,false,pos,y,span,h))return;
            if(WorkAi.Known(ai) && main && h>=32*limits.Count){
                int band=h/limits.Count;
                foreach(var q in limits.OrderBy(OrderInCell)){
                    AccountBand(g,q,q.DisplayLabel,pos,y,span,band);
                    y+=band;
                }
                return;
            }
            if(main && limits.Count==1 && h>=64){
                var first=limits[0];
                h-=19;
                string when=first.ResetUtc==DateTime.MinValue?"観測 "+Time(first.Utc):"更新 "+Time(first.ResetUtc);
                string prediction=src==null?Desk.Estimate(first):"";
                if(prediction.StartsWith("あと") && TextWidth(g,prediction+"   "+when,small)<=span)when=prediction+"   "+when;
                if(TextWidth(g,when,small)>span && first.ResetUtc!=DateTime.MinValue)
                    ResetLine(g,first,pos,y+h,span);
                else TextAt(g,when,small,muted,pos,y+h,span,18);
            }
            int lines=main?Math.Max(1,Math.Min(4,h/19)):1;
            if(limits.Count<=lines){
                int gutter=lines>1?2:0;
                int lh=Math.Min(30,(h-2*gutter)/limits.Count);
                int top=y+(h-lh*limits.Count)/2;
                foreach(var q in limits.OrderBy(OrderInCell)){
                    AccountGauge(g,q,pos,top,span,lh,main || span<96);
                    top+=lh;
                }
                return;
            }
            // Compact rows show both windows where they fit; otherwise the
            // tightest window wins. All windows remain in the cell's details.
            var pair=limits.OrderBy(q=>q.Remaining).Take(2).OrderBy(OrderInCell).ToList();
            int half=(span-9)/2;
            if(limits.Count==2 && pair.All(q=>TextWidth(g,MiniTag(AccountTag(q)),small)+TextWidth(g,Percent(q,Metric==1),skyline)+4<=half)){
                AccountGauge(g,pair[0],pos,y,half,h,true);
                AccountGauge(g,pair[1],pos+span-half,y,half,h,true);
                return;
            }
            int more=limits.Count-lines;
            int height=h/lines;
            int i=0;
            foreach(var q in limits.OrderBy(a=>a.Remaining).Take(lines).OrderBy(OrderInCell)){
                bool marker=++i==lines;
                if(SharedFamily(q) && height>=32 && marker){
                    FamilyGauge(g,q,pos,y+(i-1)*height,span,height,21);
                    TextAt(g,"+"+more,small,indigo,pos+span-21,y+(i-1)*height+16,21,height-16,true);
                    continue;
                }
                if(marker && height>=32 && TextWidth(g,MiniTag(AccountTag(q)),small)+TextWidth(g,Percent(q,Metric==1),skyline)+26>span){
                    int top=y+(i-1)*height;
                    string name=AccountTag(q);
                    if(TextWidth(g,name,small)>span)name=MiniTag(name);
                    TextAt(g,name,small,muted,pos,top,span,16);
                    TextAt(g,Percent(q,Metric==1),skyline,StateTone(q,true),pos,top+16,span-17,height-16);
                    TextAt(g,"+"+more,small,indigo,pos+span-17,top+16,17,height-16,true);
                    continue;
                }
                AccountGauge(g,q,pos,y+(i-1)*height,span-(marker?22:0),height,main);
                if(marker)TextAt(g,"+"+more,small,indigo,pos+span-21,y+(i-1)*height,21,height,true);
            }
        }
        void PaintAccounts(Graphics g,DateTime now){
            int width=rosterWidth,height=SelfBottom-3;
            Box(g,0,0,width,height,10,Color.White,line);
            var soft=Color.FromArgb(246,248,253);
            Box(g,1,1,width-2,head-1,9,soft,Color.Empty);
            if(memberWidth>=105)TextAt(g,"期間",small,muted,7,0,29,head);
            if(CreditWidth>0)CreditHeader(g);
            for(int j=0;j<ColumnsPerPage;j++){
                string ai=LabelFor(j);if(ai=="")continue;
                int x=Step(j),w=ColumnEnd(j)-x;
                bool selected=LocalFilter==ai || (overHeading && pointAI==ai);
                if(selected)Box(g,x+1,2,w-2,head-4,7,tint,Color.Empty);
                int icon=head>=34?23:20;
                string display=HomeName(ai);
                if(TextWidth(g,display,skyline)>w-4)
                    display=ai=="Claude Code"?"Claude":ai=="Antigravity"?"AG":display;
                bool withIcon=TextWidth(g,display,skyline)+icon+14<=w;
                int label=withIcon?w-icon-14:w-4;
                var f=TextWidth(g,display,strong)<=label?strong:TextWidth(g,display,skyline)<=label?skyline:condensed;
                if(withIcon){
                    Badge(g,ai,x+5,(head-icon)/2,icon);
                    TextAt(g,display,f,selected?indigo:ink,x+icon+10,0,label,head);
                }else CenterCredit(g,display,f,selected?indigo:ink,x,0,w,head);
            }
            int y=head;
            int first=NextSlot();
            for(int index=0;index<=visibleAccounts;index++){
                int i=index==0?1:FirstExtra+index-1;
                int h=i==1?primaryHeight:heights[i];
                bool hot=accountOver==i,has=Occupied(i);
                bool firstEmpty=!has && i==first && !accountError;
                bool focus=Focused && focusName=="" && accountFocus==i;
                if(hot || i==1 || i%2==1)
                    Box(g,1,y,width-2,h,2,hot?tint:i==1?Color.FromArgb(244,245,255):Color.FromArgb(250,251,254),Color.Empty);
                Divider(g,1,y,width-2);
                int chip=Math.Min(22,h-2);
                if(has || hot)Box(g,7,y+(h-chip)/2,25,chip,6,i==1?indigo:tint,Color.Empty);
                TextAt(g,i.ToString("00"),skyline,i==1?Color.White:has?indigo:muted,12,y,24,h);
                string name=firstEmpty?(memberWidth<109?"＋ 追加":"＋ 追加する"):RowTitle(i);
                if(!has && hot)name=memberWidth<109?"＋ 追加":"＋ 追加する";
                int line2=i==1 && h>=40?18:0;
                TextAt(g,name,has?skyline:small,firstEmpty || hot?indigo:has?ink:muted,38,y,memberWidth-42,h-line2);
                if(line2>0)TextAt(g,memberWidth<108?"詳細":"全枠の詳細",small,indigo,38,y+h/2+2,memberWidth-39,line2);
                for(int j=0;j<ColumnsPerPage;j++){
                    string ai=LabelFor(j);if(ai=="")continue;
                    int x=Step(j),w=ColumnEnd(j)-x;
                    if((hot && pointAI==ai) || (focus && focusAI==ai))
                        Box(g,x+1,y+1,w-2,h-2,5,Color.FromArgb(235,234,255),focus && focusAI==ai?indigo:Color.Empty);
                    AccountCell(g,i,ai,x,y,w,h,now);
                }
                if(CreditWidth>0)CreditCell(g,i,y,h,hot && pointAI==DuetColumn,focus && focusAI==DuetColumn,now);
                y+=h+(i==1?duetHeight:0);
            }
            using(var pen=new Pen(line,Math.Max(1,D(1)))){
                for(int j=0;j<ColumnsPerPage;j++)if(LabelFor(j)!="")g.DrawLine(pen,D(Step(j)),D(4),D(Step(j)),D(height-3));
                if(CreditWidth>0)g.DrawLine(pen,D(CreditLeft),D(4),D(CreditLeft),D(height-3));
            }
        }
    }
}
