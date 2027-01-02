using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;

namespace UsageSessions
{
    // The first row is local and fixed. Shared summaries never enter the task grid.
    internal sealed partial class TeamGrid : Control
    {
        internal List<MemberUsage> People=new List<MemberUsage>();
        internal readonly List<string> Sources=new List<string>();
        readonly List<MemberUsage> shown=new List<MemberUsage>();
        readonly Dictionary<string,MemberCell> mine=new Dictionary<string,MemberCell>();
        readonly Dictionary<string,string> planSources=new Dictionary<string,string>();
        internal Action Changed,AddMember;
        internal Action<string> FilterLocal;
        internal Action<string,string> Details;
        internal int Metric,Page;
        internal bool LowOnly,Masked,Failed;
        internal DateTime ReadAt{get;private set;}
        internal int LowCount;
        internal string LocalFilter="";
        // Muse can report a local subscription without becoming a shared/task provider.
        bool IncludeLocalMeters {get{return Metric<2 || Metric==4;}}
        // Keep the work providers on Home even before their first recorded
        // request. This does not register a connector or grant sharing rights.
        static readonly string[] WorkColumns={WorkAi.Copilot,WorkAi.Gemini};
        internal static string HomeName(string ai){return ai==WorkAi.Copilot?"Copilot":ai;}
        // All built-in providers stay on the first page, even at minimum window size.
        int ColumnsPerPage {get{return (IncludeLocalMeters?Feeds.QuotaSources.Length:Feeds.Sources.Length)+WorkColumns.Length;}}
        internal int Pages {get{return Math.Max(1,(Sources.Count+ColumnsPerPage-1)/ColumnsPerPage);}}
        IEnumerable<string> Displayed(Snapshot s){
            var main=IncludeLocalMeters?Feeds.QuotaSources:Feeds.Sources;
            return main.Concat(WorkColumns).Concat(s==null?Enumerable.Empty<string>():s.Providers).Distinct();
        }
        internal void SetPageWidth(int width){
            // Spend spare space on the account name only after the meter labels fit.
            memberWidth=width<920?90:width<1090?103:Math.Max(114,Math.Min(175,width/(ColumnsPerPage+1)));
        }
        internal int PageFor(string provider,Snapshot snapshot=null){
            var items=snapshot==null?Sources:Displayed(snapshot).ToList();
            return Math.Max(0,items.IndexOf(provider))/ColumnsPerPage;
        }
        readonly ToolTip hover=new ToolTip {InitialDelay=350,ReshowDelay=80,AutoPopDelay=18000};
        internal readonly ComboBox period=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="利用枠の期間を揃えて比較"};
        int estimateHeight,limitHeight,unit,gap,ownHeight,bodyY;
        bool overHeading;
        int SelfBottom{get{return head+row+extra;}}
        int duetHeight;
        int CardsBottom{get{return SelfBottom-duetHeight;}}
        readonly VScrollBar scroll=new VScrollBar{Visible=false,TabStop=false,AccessibleName="メンバーの一覧をスクロール"};
        readonly float factor;
        readonly Font condensed,small,body,strong,number,medium,skyline,badgeText;
        readonly Color ink=Color.FromArgb(32,40,68),muted=Color.FromArgb(88,101,132),line=Color.FromArgb(222,227,240);
        readonly Color indigo=Color.FromArgb(81,73,216),red=Color.FromArgb(185,56,43),amber=Color.FromArgb(149,85,8);
        readonly Color page=Color.FromArgb(244,246,251),tint=Color.FromArgb(239,238,255);
        int memberWidth,head,row,foot,extra,slots,rosterWidth;
        string focusName="",focusAI="",pointName=null,pointAI="";
        Point accountPointer;
        bool compact;
        int D(int v){return (int)Math.Round(factor*v);}
        int W{get{return (int)Math.Round(Width/factor);}}
        int Step(int i){
            // A short final page of user-defined providers uses the
            // available width. Draw, pointer and keyboard all use this grid.
            int count=Sources.Count-Page*ColumnsPerPage;
            if(Page>0 && count>0 && count<ColumnsPerPage)
                return memberWidth+(rosterWidth-memberWidth)*Math.Min(i,count)/count;
            return ColumnStep(i);
        }
        bool GapAfter(int col){return !Matrix && col+1<ColumnsPerPage && LabelFor(col+1)!="";}
        int BodyEnd{get{return head+row*slots+extra;}}
        string LabelFor(int col){int k=Page*ColumnsPerPage+col;return k<0 || k>=Sources.Count?"":Sources[k];}
        MemberUsage Person(string name){return name==""?null:shown.FirstOrDefault(x=>x.Name==name);}
        string At(int r){return r==0?"":shown[scroll.Value+r-1].Name;}
        MemberCell Pick(string name,string ai){
            if(String.IsNullOrEmpty(ai))return null;
            if(name==""){MemberCell c;return mine.TryGetValue(ai,out c)?c:null;}
            var p=Person(name);return p==null?null:p.Cells.FirstOrDefault(c=>c.Provider==ai);
        }
        internal TeamGrid(float scale)
        {
            factor=scale;DoubleBuffered=true;ResizeRedraw=true;BackColor=page;TabStop=true;SetStyle(ControlStyles.Selectable,true);
            AccessibleRole=AccessibleRole.Table;AccessibleName="自分とメンバーの AI 利用状況";
            condensed=new Font("Yu Gothic UI",8.25f);small=new Font("Yu Gothic UI",9);body=new Font("Yu Gothic UI",10);
            strong=new Font(body,FontStyle.Bold);number=new Font("Segoe UI",16,FontStyle.Bold);
            medium=new Font("Segoe UI",12,FontStyle.Bold);skyline=new Font("Yu Gothic UI",9,FontStyle.Bold);
            badgeText=new Font("Segoe UI",10,FontStyle.Bold);
            period.Font=small;period.FlatStyle=FlatStyle.Standard;period.BackColor=Color.White;period.ForeColor=ink;period.Items.AddRange(new[]{"全枠","5時間","週間","月間"});
            period.SelectedIndex=0;
            period.SelectedIndexChanged+=delegate{Rebuild();};
            Controls.Add(period);
            Controls.Add(ownScroll);
            ownScroll.ValueChanged+=delegate{
                ForgetHover();
                if(Matrix && focusName=="" && accountFocus>1){
                    accountFocus=Math.Max(FirstExtra,Math.Min(FirstExtra+visibleAccounts-1,accountFocus));
                    Describe();
                }
            };
            Controls.Add(scroll);scroll.ValueChanged+=delegate{ForgetHover();Invalidate();};
        }
        internal void SetPeople(List<MemberUsage> people,DateTime stamp,bool failed){
            People=Masked || failed?new List<MemberUsage>():people;
            Failed=!Masked && failed;ReadAt=Masked?DateTime.MinValue:stamp;
            Rebuild();
        }
        internal void HideMembers(bool hide){
            Masked=hide;LowOnly=false;Metric=0;Page=0;focusName=focusAI="";
            if(hide)SetPersonal(new List<PersonalReading>(),false);
            accountFocus=1;accountOver=0;
            SetPeople(new List<MemberUsage>(),DateTime.MinValue,false);period.SelectedIndex=0;
        }
        Snapshot last;
        static string MeterPlan(IEnumerable<Quota> items,DateTime now){
            var names=items.Where(q=>q.Fresh(now) && !PreviousMuse(q) && AccountData.ValidPlan(q.LocalPlan))
                .Select(q=>q.LocalPlan).Distinct().Take(2).ToList();
            return names.Count==1?names[0]:"";
        }
        internal void InvalidateLocal(){last=null;}
        internal void SetLocal(Snapshot s,List<AccountData> accounts,Dictionary<string,string> status,string selected){
            LocalFilter=selected;
            if(last!=s){
                last=s;mine.Clear();planSources.Clear();
                var local=DateTime.Now;
                string periodKey=Activity.Period(local);
                foreach(var ai in s.QuotaProviders.Concat(WorkColumns).Distinct()){
                    var x=new MemberCell{Provider=ai,Updated=s.Loaded.ToUniversalTime()};
                    x.Quotas=DisplayMeters(s.Quotas.Where(q=>q.Provider==ai)).OrderBy(q=>q.Remaining).ToList();
                    var a=accounts.FirstOrDefault(b=>b.Provider==ai && b.Month==periodKey);
                    if(a!=null){x.Paid=a.Paid;x.Plan=a.Plan;planSources[ai]=a.AwaitWeb?"Web 確認待ち":a.Origin;}
                    if(ai=="Muse"){
                        var meters=x.Quotas.Where(q=>q.LocalMeter).ToList();
                        string plan=MeterPlan(meters,local.ToUniversalTime());
                        if(plan!=""){
                            x.Plan=plan;
                            planSources[ai]=meters.Any(q=>q.LocalPlan==plan && (q.Detail??"").StartsWith("Muse 公式 Web"))?"公式 Web":"公式画面";
                        }
                    }
                    int count=s.MonthCount(ai,local);
                    if(count>0)x.Conversations=count;
                    x.Running=s.WorkRows.Count(r=>r.State=="作業中" && r.WorkProvider==ai);x.RunningKnown=true;
                    string msg;x.Info=status.TryGetValue(ai,out msg)?msg:"";
                    mine[ai]=x;
                }
                Rebuild();
            }else{
                // Personal and Duet updates may arrive independently of the
                // current local snapshot.
                RefreshAccountHint();Describe();Invalidate();
            }
        }
        internal static bool Current(Quota q,bool own,DateTime now){
            return q!=null && (own?q.Fresh(now):q.Utc<=now.AddMinutes(2) && q.Utc>=now.AddMinutes(-30));
        }
        internal static Quota Primary(MemberCell c,bool own,DateTime now){
            if(c==null)return null;
            return c.Quotas.Where(q=>Current(q,own,now)).OrderBy(q=>q.Remaining).FirstOrDefault()
                ??c.Quotas.OrderByDescending(q=>q.Utc).FirstOrDefault();
        }
        internal static bool Low(MemberUsage p,DateTime now){
            return p.Cells.Any(c=>c.Quotas.Any(q=>Current(q,false,now) && q.Remaining<=15));
        }
        internal static int PlanBreak(string name){
            int best=name.LastIndexOf(' ');
            for(int i=best-1;i>0;i--)
                if(name[i]==' ' && Math.Abs(2*i+1-name.Length)<Math.Abs(2*best+1-name.Length))best=i;
            return best;
        }
        internal static bool Fits(string label,int kind){
            if(kind==0)return true;
            string v=label??"";
            if(v.EndsWith(" (2)",StringComparison.Ordinal))v=v.Substring(0,v.Length-4);
            string end=v.Substring(v.LastIndexOf(' ')+1);
            if(kind==1)return end=="5時間" || end=="5h" || end=="5時間枠";
            if(kind==2)return end=="7日" || end=="週間" || end=="週" || end=="7日間" || end=="週間枠";
            return end=="月間" || end=="月次";
        }
        // Preserve the original storage keys used by the forecast history. Only
        // sources that actually report the weekly scope can supply that suffix.
        internal static string Scope(Quota q){
            string v=q.DisplayLabel,d=q.Detail??"";
            if(q.Provider!="Claude Code")return v;
            bool measured=(d=="自動共有" && (v=="7日" || ModelOf(q)!="" || System.Text.RegularExpressions.Regex.IsMatch(v,@"\A(?:Sonnet|Haiku|Focus)(?: [0-9]+(?:\.[0-9]+)?)?\z"))) || d.StartsWith("Claude Code /usage",StringComparison.Ordinal) || d.StartsWith("Claude Web ",StringComparison.Ordinal);
            if(v=="7日" && (measured || d=="Claude statusLine" || d.StartsWith("Claude Desktop ",StringComparison.Ordinal)))return "全モデル 7日";
            if(!measured || v=="" || v=="支出枠" || v=="日間" || v.EndsWith(" 日間",StringComparison.Ordinal) ||
                Fits(v,1) || Fits(v,2) || Fits(v,3))return v;
            return v+" 週間";
        }
        bool Match(Quota q){return Metric>=2 || Fits(Scope(q),period.SelectedIndex);}
        Quota Best(MemberCell c,bool own,DateTime now){
            if(c==null || Metric>=2 || period.SelectedIndex==0)return Primary(c,own,now);
            return Primary(new MemberCell{Quotas=c.Quotas.Where(Match).ToList()},own,now);
        }
        bool IsLow(MemberUsage p,DateTime now){
            if(Metric>=2 || period.SelectedIndex==0)return Low(p,now);
            return p.Cells.Any(c=>c.Quotas.Any(q=>Match(q) && Current(q,false,now) && q.Remaining<=15));
        }
        internal void Rebuild(){
            if(accountOver==0)ForgetHover();
            var now=DateTime.UtcNow;
            Sources.Clear();
            Sources.AddRange(Displayed(last));
            if(!Masked)Sources.AddRange(Personal.Where(p=>IncludeLocalMeters || p.Provider!="Muse" || p.Kind!="login")
                .Select(p=>p.Provider).Where(s=>!Sources.Contains(s)).Distinct().ToArray());
            Sources.AddRange(People.SelectMany(p=>p.Cells).Select(x=>x.Provider).Where(v=>!String.IsNullOrEmpty(v) && !Sources.Contains(v)).Distinct().OrderBy(v=>v).ToArray());
            Page=Math.Max(0,Math.Min(Pages-1,Page));
            LowCount=People.Count(p=>IsLow(p,now));
            shown.Clear();shown.AddRange(People.Where(p=>!LowOnly || IsLow(p,now)));
            if(Person(focusName)==null)focusName="";
            if(!Matrix)accountFocus=1;
            if(!Sources.Skip(Page*ColumnsPerPage).Take(ColumnsPerPage).Contains(focusAI) && !(focusAI==DuetColumn && CreditAfter>=0))focusAI="";
            if(Changed!=null)Changed();
            RefreshAccountHint();Describe();Invalidate();
        }
        internal int MeasureHeight(int width,int maxHeight,bool tight){
            SetPageWidth(width);
            compact=tight;
            gap=width<1000?4:width<1190?8:11;
            if(Matrix)return MeasureAccounts(width,maxHeight,tight);
            ownScroll.Visible=false;
            bool solo=shown.Count==0;
            head=tight?36:42;
            unit=tight?17:19;
            ownHeight=Metric==4?61:tight?44:51;
            int count=Metric<2?Sources.Skip(Page*ColumnsPerPage).Take(ColumnsPerPage).Where(mine.ContainsKey)
                .Select(ai=>mine[ai].Quotas.Count(Match)).DefaultIfEmpty(0).Max():0;
            if(count>=5 && !tight)unit=17;
            limitHeight=Math.Max(0,Math.Min(4,count-1))*unit;
            if(Metric<2){
                var now=DateTime.UtcNow;
                foreach(var ai in Sources.Skip(Page*ColumnsPerPage).Take(ColumnsPerPage)){
                    var groups=Groups(Pick("",ai),now);
                    int lines=GroupLines(groups);
                    if(lines==0)continue;
                    int needed=(tight?17:18)*groups.Count+(tight?19:22)*(lines-groups.Count)+4*(groups.Count-1)+4;
                    limitHeight=Math.Max(limitHeight,needed-ownHeight);
                }
            }
            // Keep forecasts aligned across providers and the member roster
            // independent of local limits. No placeholder member row.
            estimateHeight=solo && count>0 && !Masked?2*unit+7:0;
            int fixedHeight=head+ownHeight+limitHeight+estimateHeight+(tight?8:10);
            int minimum=tight?158:175;
            if(solo && Metric<2)fixedHeight=Math.Max(fixedHeight,Math.Min(minimum,maxHeight));
            bodyY=fixedHeight-estimateHeight-(tight?6:8);
            foot=solo && (Failed || Masked || LowOnly || ReadAt==DateTime.MinValue)?(tight?22:26):0;
            duetHeight=ShowPcCredit?(tight?25:40):0;
            fixedHeight+=duetHeight;
            int members=solo?0:Math.Min(shown.Count,Math.Max(1,(maxHeight-fixedHeight)/41));
            row=members==0?44:Math.Max(41,Math.Min(tight?45:50,(maxHeight-fixedHeight)/members));
            slots=members+1;
            extra=fixedHeight-head-row;
            bool overflow=shown.Count>members;
            rosterWidth=width-(overflow?18:0);
            scroll.Visible=overflow;
            scroll.LargeChange=Math.Max(1,members);scroll.SmallChange=1;
            scroll.Maximum=Math.Max(0,shown.Count-1);
            scroll.Value=Math.Min(scroll.Value,Math.Max(0,shown.Count-members));
            scroll.SetBounds(D(width-18),D(SelfBottom),D(18),D(members*row));
            int pad=memberWidth<144?9:12;
            period.Visible=Metric<2;
            period.SetBounds(D(pad),D(head+15),D(memberWidth-gap-2*pad),period.PreferredHeight);
            return BodyEnd+foot;
        }
        static string Time(DateTime u){return u==DateTime.MinValue?"—":u.ToLocalTime().ToString(u.ToLocalTime().Date==DateTime.Today?"HH:mm":"M/d HH:mm");}
        static string Value(string text){return String.IsNullOrWhiteSpace(text)?"—":text;}
        static string Percent(Quota q,bool used){return q.DisplayPercent(used);}
        static string Count(MemberCell c){return c!=null && c.Conversations.HasValue?c.Conversations.Value.ToString("N0")+" 件":"—";}
        string Caption(string name,string ai,bool full){
            var c=Pick(name,ai);var p=Person(name);
            string who=p==null?"自分":name;
            if(ai=="")return p==null?"AI 名で全利用枠の詳細を開き、数字で自分のセッションを絞り込みます。":
                name+"　"+p.Status+"　"+(p.Encrypted?"暗号化":"平文")+"　最新の記録 "+Time(p.Updated)+"　クリックで内訳";
            string prefix=who+"   /   "+ai+"　　";
            if(c==null)return prefix+(p==null?"未取得":"共有された記録がありません");
            string sep=full?"\n":"　　";
            var entries=new List<string>();var now=DateTime.UtcNow;
            var first=Best(c,p==null,now);
            foreach(var q in DisplayMeters(c.Quotas.Where(Match)).OrderByDescending(x=>x==first)){
                string text=(Current(q,p==null,now)?"":"過去  ")+ReportScope(q)+"   残り "+Percent(q,false)+"  ・  使用 "+Percent(q,true);
                if(q.WeeklyOnly)text+="   5時間枠は対象外です。";
                text+="   "+Time(q.Utc)+" 観測";
                if(p==null){
                    if(q.LocalMeter){
                        if(PreviousMuse(q))text="前回 "+text;
                        text+="   "+TokenBalance(q)+"   リセット "+ResetStamp(q);
                    }
                    else if(q.SakanaApi && q.ResetUtc!=DateTime.MinValue)text+="   リセット "+ResetStamp(q);
                    else if(q.ResetUtc!=DateTime.MinValue)text+="   "+Time(q.ResetUtc)+(q.Provider=="Codex"?" リセット予定":" 更新予定");
                    else if(q.GrokResetClock!="")text+="   リセット "+ResetStamp(q);
                    else if(q.SakanaAwaitingStart)text+="   初回利用から5時間後にリセット。利用後に日時を自動表示します。";
                    else if(MissingOfficialReset(q))text+="   リセット日時は未提供";
                    if(Current(q,true,now))text+="   "+Desk.Estimate(q);
                    if(full && !q.LocalMeter)text+="  "+(q.GrokResetClock!=""?"Grok Build /usage":Feeds.Clean(q.Detail,54));
                }else text+="   "+q.Detail;
                entries.Add(text);
            }
            if(first==null)entries.Add(c.Quotas.Count>0?"対象の利用枠なし":p==null?Value(c.Info):"利用枠は未共有・不明");
            if(full && Metric<2 && ai=="Claude Code"){
                entries.Add("Opus と Fable / Mythos の区分で表示します。全モデル枠は各モデルに共通です。");
                entries.Add("Max・Ultra では Fable と Mythos が同じ週枠を使い、全体の残量も消費します。");
                if(p==null && duetHeight>0 && ShowPcCredit)entries.Add(DuetSummary());
            }
            if(full && Metric<2 && ai=="Sakana" && (c.Quotas.Count==0 || c.Quotas.Any(q=>Category(q)=="プラン枠")))
                entries.Add("Sakana のプラン枠は期間ごとの値です。モデル別の内訳は含みません。");
            if(ai=="Sakana" && !Masked && Metric<2 && p==null && c.Quotas.Count==0 && last!=null)
                foreach(var old in SakanaLink.Recent(last.SakanaLast,now).Where(Match))
                    entries.Add("前回 "+Time(old.Utc)+"  "+old.Label+"  残り "+old.Percent+"（現在は未確認）");
            if(!Masked && ai!="Muse"){
                string more="今月 "+Count(c)+"　支払済み "+Value(c.Paid)+"　プラン "+Value(c.Plan);
                if(p==null && planSources.ContainsKey(ai) && planSources[ai]!="")more+="（"+planSources[ai]+"）";
                if(c.RunningKnown)more+="　作業中 "+c.Running+" 件";
                if(p!=null)more+="　"+(p.Encrypted?"暗号化":"平文")+"　記録 "+Time(c.Updated);
                if(Metric>=2)entries.Insert(0,more);else entries.Add(more);
            }
            if(!Masked && p==null && ai=="Muse" && planSources.ContainsKey(ai))
                entries.Insert(0,"プラン "+c.Plan+"（"+planSources[ai]+"）");
            if(full && p==null && ai=="Muse"){
                entries.Add("各行の「＋ ログイン」から Muse 公式ログインを行います。最大10アカウントまで接続できます。");
                entries.Add("メインの連携は 01 のマス、追加分は各行のマスから確認・変更できます。");
                entries.Add("連携後は Muse を閉じても、本アプリの起動中は"+UsageSchedule.Timing("約4分ごと")+"に確認します。日時はこの PC の現地時刻です。");
                entries.Add("メインのみ、未連携で自動取得を有効にすると Muse の「設定 → 一般」も読み取れます。日付のみなら時刻は不明です。");
            }
            else if(full)entries.Add(p==null?"数字をクリックでセッションを絞り込み　・　AI 名をクリックで全利用枠を確認":"クリックでメンバーの内訳");
            return prefix+String.Join(sep,entries);
        }
        void Describe(){
            if(Matrix && focusName=="" && (accountFocus>1 || LoginCell(accountFocus,focusAI))){AccessibleDescription=AccountHint(accountFocus,focusAI);return;}
            AccessibleDescription=focusAI==""?"矢印で選択、Enter で内訳、自分の行でスペースを押すと絞り込み。":Caption(focusName,focusAI,true);
        }
        static Color Mark(string name){
            switch(name){
                case "Codex": return Color.FromArgb(11,120,104);
                case "Claude Code": return Color.FromArgb(189,82,43);
                case "Grok": return Color.FromArgb(37,49,76);
                case "Kimi": return Color.FromArgb(109,69,194);
                case "Antigravity": return Color.FromArgb(38,100,202);
                case "Sakana": return Color.FromArgb(172,57,105);
                case "Muse": return Color.FromArgb(0,112,163);
                case WorkAi.Copilot: return Color.FromArgb(8,108,156);
                case WorkAi.Gemini: return Color.FromArgb(102,72,190);
                default:return Color.FromArgb(77,90,121);
            }
        }
        static Color Fade(Color c,int strength){
            return Color.FromArgb(255-(255-c.R)*strength/100,255-(255-c.G)*strength/100,255-(255-c.B)*strength/100);
        }
        static GraphicsPath Rounded(float x,float y,float w,float h,float radius){
            var path=new GraphicsPath();
            float d=Math.Min(radius*2,Math.Min(w,h));
            path.AddArc(x,y,d,d,180,90);
            path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90);
            path.AddArc(x,y+h-d,d,d,90,90);
            path.CloseFigure();return path;
        }
        void Box(Graphics g,int x,int y,int w,int h,int r,Color fill,Color border){
            if(w<1 || h<1)return;
            int l=D(x),t=D(y);
            float stroke=border==Color.Empty?0:Math.Max(1f,factor);
            float dw=D(x+w)-l-stroke,dh=D(y+h)-t-stroke;
            if(dw<=0 || dh<=0)return;
            using(var p=Rounded(l+stroke/2,t+stroke/2,dw,dh,r*factor)){
                using(var b=new SolidBrush(fill))g.FillPath(b,p);
                if(stroke>0)using(var pen=new Pen(border,stroke))g.DrawPath(pen,p);
            }
        }
        void Divider(Graphics g,int x,int y,int w){
            using(var b=new SolidBrush(line))g.FillRectangle(b,D(x),D(y),D(w),Math.Max(1,D(1)));
        }
        void Arrow(Graphics g,int x,int y,Color tone){
            using(var pen=new Pen(tone,1.45f*factor)){
                pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                g.DrawLines(pen,new[]{new Point(D(x-2),D(y-4)),new Point(D(x+2),D(y)),new Point(D(x-2),D(y+4))});
            }
        }
        // Draw from simple shapes at the actual display scale. Color is never
        // the sole means of telling providers or low quotas apart.
        void Badge(Graphics g,string ai,int x,int y,int size){
            Color c=ai==""?indigo:Mark(ai);
            Box(g,x,y,size,size,7,Fade(c,11),Color.Empty);
            var state=g.Save();
            g.TranslateTransform(D(x),D(y));
            g.ScaleTransform(size*factor/24f,size*factor/24f);
            bool generic=false;
            using(var stroke=new Pen(c,2f))
            using(var fill=new SolidBrush(c)){
                stroke.StartCap=stroke.EndCap=LineCap.Round;stroke.LineJoin=LineJoin.Round;
                switch(ai){
                    case "":
                        g.FillEllipse(fill,8.5f,4.2f,7,7);
                        g.FillPie(fill,5,13,14,12,180,180);break;
                    case "Codex":
                        g.DrawLines(stroke,new[]{new Point(8,8),new Point(4,12),new Point(8,16)});
                        g.DrawLine(stroke,14,5,10,19);
                        g.DrawLines(stroke,new[]{new Point(16,8),new Point(20,12),new Point(16,16)});break;
                    case "Claude Code":
                        for(int i=0;i<6;i++){
                            double angle=i*Math.PI/6;
                            float dx=(float)Math.Cos(angle)*7.3f,dy=(float)Math.Sin(angle)*7.3f;
                            g.DrawLine(stroke,12-dx,12-dy,12+dx,12+dy);
                        }break;
                    case "Grok":
                        g.DrawArc(stroke,5,5,14,14,-16,152);
                        g.DrawArc(stroke,5,5,14,14,164,152);
                        g.DrawLine(stroke,6,18,19,5);break;
                    case "Kimi":
                        stroke.Width=2.5f;g.DrawLine(stroke,6,5,6,19);g.DrawLine(stroke,6,13,13,6);
                        g.DrawLine(stroke,10,10,17,18);g.FillEllipse(fill,16,4,4,4);break;
                    case "Antigravity":
                        stroke.Width=2.5f;
                        g.DrawBezier(stroke,4,17,11,17,8,6,12,6);g.DrawBezier(stroke,12,6,16,6,13,17,20,17);
                        g.FillEllipse(fill,10,14,4,4);break;
                    case "Muse":
                        stroke.Width=2.4f;
                        g.DrawLines(stroke,new[]{new Point(5,18),new Point(6,6),new Point(12,14),new Point(18,6),new Point(19,18)});break;
                    case "Sakana":
                        g.FillPolygon(fill,new[]{new Point(4,7),new Point(10,12),new Point(4,17)});
                        g.FillEllipse(fill,8,7,12,10);g.FillEllipse(Brushes.White,15,10,2.6f,2.6f);break;
                    default:generic=true;break;
                }
            }
            g.Restore(state);
            if(generic)Initial(g,HomeName(ai),x,y,size,c);
        }
        void Initial(Graphics g,string value,int x,int y,int size,Color tone){
            if(String.IsNullOrEmpty(value))return;
            string first=System.Globalization.StringInfo.GetNextTextElement(value);
            TextRenderer.DrawText(g,first,badgeText,new Rectangle(D(x),D(y),D(size),D(size)),tone,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
        }
        void TextAt(Graphics g,string value,Font f,Color color,int x,int y,int w,int h,bool right=false){
            if(w<=0 || String.IsNullOrEmpty(value))return;
            var flags=TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(g,value,f,new Rectangle(D(x),D(y),D(w),D(h)),color,flags|(right?TextFormatFlags.Right:TextFormatFlags.Left));
        }
        int TextWidth(Graphics g,string text,Font font){
            return (int)Math.Ceiling(TextRenderer.MeasureText(g,text,font,Size.Empty,
                TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width/factor);
        }
        string FitLabel(Graphics g,Quota q,int width){
            string name=Scope(q);
            if(TextWidth(g,name,small)<=width)return name;
            string condensed=q.Provider=="Codex"?MiniTag(name):Short(name);
            if(TextWidth(g,condensed,small)<=width)return condensed;
            return condensed.Replace(" 7日","7日").Replace(" 5h","5h").Replace("全体","全");
        }
        IEnumerable<Quota> More(MemberCell c,Quota first,DateTime now){
            var other=c.Quotas.Where(q=>q!=first && Match(q));
            if(c.Provider=="Claude Code")
                other=other.OrderBy(q=>!Current(q,true,now)?3:Scope(q)=="全モデル 7日"?0:q.Label=="5時間"?1:2);
            return other.Take(limitHeight/unit);
        }
        Color StateTone(Quota q,bool fresh){
            return !fresh?muted:q.Remaining<=15?red:q.Remaining<=30?amber:ink;
        }
        void Bar(Graphics g,int x,int y,int w,int h,Quota q,bool fresh){
            Color color=q==null || !fresh?muted:q.Remaining<=15?Color.FromArgb(210,74,53):
                q.Remaining<=30?Color.FromArgb(218,142,35):Color.FromArgb(21,151,126);
            Box(g,x,y,w,h,h,line,Color.Empty);
            if(q==null || !fresh)return;
            double value=Metric==1?100-q.Remaining:q.Remaining;
            if(value>0)Box(g,x,y,Math.Min(w,Math.Max(2,(int)Math.Round(w*value/100))),h,h,color,Color.Empty);
        }
        string MetricValue(MemberCell c){
            return c==null?"—":Metric==2?Count(c):Metric==3?Value(c.Paid):Value(c.Plan);
        }
        void Profile(Graphics g){
            int w=memberWidth-gap,pad=w<141?9:12;
            Box(g,0,1,w,CardsBottom-2,12,Color.FromArgb(236,236,253),Color.FromArgb(219,220,246));
            Badge(g,"",pad,(head-25)/2,25);
            TextAt(g,"自分",strong,ink,pad+33,0,w-pad-36,head);
            if(Metric>=2){
                TextAt(g,Metric==2?"今月の会話数":Metric==3?"今月の支払い":"契約プラン",skyline,indigo,pad,head,w-pad-3,ownHeight);
                return;
            }
            TextAt(g,"比較する期間",small,muted,pad,head-4,w-pad-3,18);
            int y=head+44;
            if(!Masked && bodyY-y>22){
                if(overHeading && pointName=="" && pointAI=="")
                    Box(g,pad-4,y,w-2*pad+8,22,6,Color.White,Color.Empty);
                TextAt(g,"全枠の詳細",skyline,indigo,pad,y,w-pad-21,22);
                Arrow(g,w-pad-3,y+11,indigo);
            }
            if(estimateHeight>0){
                Divider(g,pad,bodyY,w-pad*2);
                TextAt(g,"使い切る目安",small,muted,pad,bodyY+4,w-pad-4,unit);
                TextAt(g,"次のリセット",small,muted,pad,bodyY+4+unit,w-pad-4,unit);
            }
        }
        void ProviderCard(Graphics g,int col,DateTime now){
            string ai=LabelFor(col);
            if(ai=="")return;
            int x=Step(col),w=Step(col+1)-x-(GapAfter(col)?gap:0);
            bool slim=w<138;
            int inset=w<92?4:slim?8:12,start=x+inset,span=w-2*inset;
            bool hot=pointName=="" && pointAI==ai;
            bool active=LocalFilter==ai,focused=Focused && focusName=="" && focusAI==ai;
            Color edge=active || focused?indigo:hot?Color.FromArgb(154,151,229):line;
            Box(g,x,1,w,CardsBottom-2,12,active?tint:hot?Color.FromArgb(250,250,255):Color.White,edge);
            var c=Pick("",ai);
            int badge=slim?21:26;
            int margin=slim?5:8;
            bool showBadge=TextWidth(g,HomeName(ai),skyline)+badge+margin+2<=span;
            if(showBadge)Badge(g,ai,start,(head-badge)/2,badge);
            int titleX=start+(showBadge?badge+margin:0);
            var groups=Groups(c,now);
            int omitted=Metric>=2 || c==null?0:c.Quotas.Count(Match)-(groups.Count>0?groups.Sum(v=>v.Values.Count):5);
            int titleSpace=start+span-titleX;
            int tagWidth=omitted>0?TextWidth(g,"+"+omitted,small)+4:0;
            string title=ai=="Claude Code" && TextWidth(g,ai,skyline)+tagWidth>titleSpace?"Claude":HomeName(ai);
            if(title=="Antigravity" && TextWidth(g,title,skyline)>titleSpace-tagWidth)title="AG";
            Font titleFont=TextWidth(g,title,strong)+Math.Max(11,tagWidth)<=titleSpace?strong:
                TextWidth(g,title,skyline)+tagWidth<=titleSpace?skyline:condensed;
            bool arrow=c!=null && !Masked && Metric<2 && omitted<=0 && TextWidth(g,title,titleFont)+10<=titleSpace;
            int labelWidth=titleSpace-tagWidth-(arrow?10:0);
            TextAt(g,title,titleFont,hot && overHeading?indigo:ink,titleX,0,labelWidth,head);
            if(omitted>0)TextAt(g,"+"+omitted,small,indigo,start+span-tagWidth,0,tagWidth,head,true);
            else if(arrow)Arrow(g,start+span-3,head/2,hot?indigo:muted);
            if(Metric>=2){
                string text=MetricValue(c);
                var font=TextWidth(g,text,number)<=span?number:TextWidth(g,text,strong)<=span?strong:small;
                if(Metric==4 && text=="—")TextAt(g,"未取得",small,muted,start,head-3,span,ownHeight);
                else if(Metric==4 && TextWidth(g,text,strong)>span && text.Contains(" ")){
                    int split=PlanBreak(text);
                    string firstLine=text.Substring(0,split),secondLine=text.Substring(split+1);
                    TextAt(g,firstLine,TextWidth(g,firstLine,strong)<=span?strong:small,ink,start,head,span,21);
                    TextAt(g,secondLine,TextWidth(g,secondLine,strong)<=span?strong:small,ink,start,head+21,span,21);
                }else TextAt(g,text,font,text=="—"?muted:ink,start,head-3,span,ownHeight-(Metric==4?12:0));
                if(Metric==4 && planSources.ContainsKey(ai))TextAt(g,planSources[ai],small,muted,start,head+ownHeight-16,span,19);
                return;
            }
            var q=Best(c,true,now);
            int meter=head+ownHeight-14;
            if(groups.Count>0){
                GroupCard(g,ai,groups,start,span,now);
                if(estimateHeight>0){
                    Divider(g,start,bodyY,span);
                    bool valid=Current(q,true,now);
                    string tag=valid?(SharedFamily(q)?"Fable/Mythos":Scope(q)=="全モデル 7日"?"全体 7日":Short(Scope(q))):"";
                    string prediction=valid?Desk.Estimate(q):"—";
                    string hint=tag+"  "+prediction;
                    TextAt(g,valid && TextWidth(g,hint,small)<=span?hint:prediction,small,muted,start,bodyY+4,span,unit);
                    TextAt(g,!valid || q.ResetUtc==DateTime.MinValue?"—":q.ResetUtc.ToLocalTime().ToString("M/d HH:mm"),small,muted,start,bodyY+4+unit,span,unit);
                }
                return;
            }
            if(q==null){
                string note=c!=null && c.Quotas.Count>0?"対象の枠なし":"未取得";
                TextAt(g,note,body,muted,start,head,span,ownHeight-18);
                Bar(g,start,meter,span,6,null,false);
                return;
            }
            bool fresh=Current(q,true,now);
            string amount=Percent(q,Metric==1);
            Font figure=number;
            int field=TextWidth(g,amount,figure)+4;
            string label=fresh?FitLabel(g,q,span-field):"過去";
            if(TextWidth(g,label,small)>span-field || compact){
                figure=medium;field=TextWidth(g,amount,figure)+4;
                if(fresh)label=FitLabel(g,q,span-field);
            }
            TextAt(g,amount,figure,StateTone(q,fresh),start,head-3,field,ownHeight-11);
            TextAt(g,label,small,muted,start+field,head,span-field,ownHeight-14,true);
            Bar(g,start,meter,span,6,q,fresh);
            int top=head+ownHeight;
            foreach(var item in More(c,q,now)){
                bool recent=Current(item,true,now);
                string value=Percent(item,Metric==1);
                int valueWidth=TextWidth(g,value,skyline)+4;
                string tag=recent?FitLabel(g,item,span-valueWidth):"過去 "+(item.Provider=="Codex"?MiniTag(Scope(item)):Short(Scope(item)));
                TextAt(g,tag,small,muted,start,top,span-valueWidth,unit);
                TextAt(g,value,skyline,StateTone(item,recent),start+span-valueWidth,top,valueWidth,unit,true);
                top+=unit;
            }
            if(estimateHeight>0){
                Divider(g,start,bodyY,span);
                TextAt(g,fresh?Desk.Estimate(q):"—",small,muted,start,bodyY+4,span,unit);
                TextAt(g,q.ResetUtc==DateTime.MinValue && q.GrokResetClock=="" && !MissingOfficialReset(q)?"—":ResetStamp(q),small,muted,start,bodyY+4+unit,span,unit);
            }
        }
        void MemberRow(Graphics g,int r,DateTime now){
            int y=SelfBottom+(r-1)*row;
            var p=shown[scroll.Value+r-1];
            bool rowHot=pointName==p.Name;
            Box(g,0,y+4,rosterWidth,row-5,9,rowHot?Color.FromArgb(248,247,255):Color.White,rowHot?Color.FromArgb(184,182,237):line);
            int left=memberWidth<145?8:11;
            int avatar=memberWidth>=155?24:0;
            if(avatar>0){
                Color mark=Mark(Feeds.Sources[(scroll.Value+r-1)%Feeds.Sources.Length]);
                Box(g,left,y+(row-avatar)/2+1,avatar,avatar,avatar,Fade(mark,10),Color.Empty);
                Initial(g,p.Name,left,y+(row-avatar)/2+1,avatar,mark);
                left+=avatar+6;
            }
            TextAt(g,p.Name,skyline,ink,left,y+4,memberWidth-left-7,(row-6)/2);
            string status=p.Status+(p.Updated!=DateTime.MinValue?"   "+Time(p.Updated):"");
            TextAt(g,status,small,p.Alert?amber:muted,left,y+row/2+1,memberWidth-left-5,(row-4)/2);
            if(CreditWidth>0)TextAt(g,"—",small,muted,CreditLeft+CreditWidth/2-6,y+3,18,row-4);
            for(int col=0;col<ColumnsPerPage;col++){
                string ai=LabelFor(col);if(ai=="")continue;
                int x=Step(col),w=ColumnEnd(col)-x-(GapAfter(col)?gap:0);
                int pad=w<85?3:w<112?5:w<138?8:12,span=w-2*pad;
                bool focused=Focused && focusName==p.Name && focusAI==ai;
                if((rowHot && pointAI==ai) || focused)Box(g,x+2,y+6,w-4,row-9,6,tint,focused?indigo:Color.Empty);
                var c=Pick(p.Name,ai);
                if(Metric>=2){
                    string value=MetricValue(c);
                    if(Metric==4 && value.Contains(" ") && TextWidth(g,value,small)>span){
                        int split=PlanBreak(value);
                        TextAt(g,value.Substring(0,split),small,ink,x+pad,y+1,span,row/2);
                        TextAt(g,value.Substring(split+1),small,ink,x+pad,y+1+row/2,span,row/2);
                    }else TextAt(g,value,TextWidth(g,value,skyline)<=span?skyline:small,value=="—"?muted:ink,x+pad,y+2,span,row-1);
                    continue;
                }
                if(GroupMember(g,c,x+pad,y,span,now))continue;
                var q=Best(c,false,now);
                if(q==null){
                    string fallback=WorkAi.Known(ai) && c!=null && c.Conversations.HasValue && !c.Quotas.Any()
                        ?"今月 "+Count(c):"—";
                    TextAt(g,fallback,small,muted,x+pad,y+2,span,row-1);continue;
                }
                string pct=Percent(q,Metric==1);
                int field=TextWidth(g,pct,strong)+4;
                bool fresh=Current(q,false,now);
                string periodName=fresh?FitLabel(g,q,span-field):"過去";
                if(row>=40 && TextWidth(g,periodName,small)>span-field){
                    int half=(row-9)/2;
                    TextAt(g,fresh?FitLabel(g,q,span):"過去",small,muted,x+pad,y,span,half);
                    TextAt(g,pct,skyline,StateTone(q,fresh),x+pad,y+half,span,half);
                }else{
                    TextAt(g,pct,strong,StateTone(q,fresh),x+pad,y+4,field,row-13);
                    TextAt(g,periodName,small,muted,x+pad+field,y+4,span-field,row-13,true);
                }
                if(fresh)Bar(g,x+pad,y+row-10,span,4,q,true);
            }
        }
        static string Short(string name){
            return (name??"").Replace("全モデル ","全体 ").Replace("Claude/GPT ","C/G ").Replace("Gemini ","Gem ").Replace(" 5時間"," 5h").Replace(" 週間"," 7日");
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            if(rosterWidth<100 || slots<1)return;
            var g=e.Graphics;
            var before=g.Save();
            try{
                g.SmoothingMode=SmoothingMode.AntiAlias;
                var now=DateTime.UtcNow;
                if(Matrix)PaintAccounts(g,now);
                else{
                    Profile(g);
                    for(int i=0;i<ColumnsPerPage;i++)ProviderCard(g,i,now);
                }
                if(duetHeight>0 && ShowPcCredit)DrawDuet(g);
                for(int r=1;r<slots;r++)MemberRow(g,r,now);
                if(foot>0){
                    string status=Masked?"メンバーの情報は非表示です。":Failed?"「メンバー」から共有設定をご確認ください。":
                        LowOnly?"残量が15%以下のメンバーはいません。":"共有状況を確認中です。";
                    TextAt(g,status,small,Failed?red:muted,5,SelfBottom,W-10,foot);
                }
                if(Focused && focusAI=="")ControlPaint.DrawFocusRectangle(g,new Rectangle(2,2,Width-5,Height-5));
            }finally{g.Restore(before);}
        }
        // The service heading and the labeled link expose the full quota
        // report. Figures filter local work, shared cells open the member view.
        int Hit(Point point,out string ai,out bool heading){
            ai="";heading=false;
            int x=(int)(point.X/factor),y=(int)(point.Y/factor);
            if(y<0 || y>=BodyEnd || x<0 || x>=rosterWidth)return -1;
            if(CreditHit(y)){heading=true;ai="Claude Code";return 0;}
            int r=y<SelfBottom?0:(y-SelfBottom)/row+1;
            if(r>=slots || r>shown.Count)return -1;
            if(r>0 && (y-SelfBottom)%row<4)return -1;
            if(x<memberWidth){
                if(r>0)return r;
                if(!Masked && Metric<2 && bodyY-head-44>22 && x<memberWidth-gap && y>=head+44 && y<head+66){
                    heading=true;return 0;
                }
                return -1;
            }
            if(CreditColumnHit(x))return -1;
            for(int j=0;j<ColumnsPerPage;j++)if(x>=Step(j) && x<ColumnEnd(j)){
                if(r==0 && GapAfter(j) && x>=Step(j+1)-gap)return -1;
                ai=LabelFor(j);if(ai=="")return -1;
                heading=r==0 && !Masked && Metric<2 && y<head;
                if(r==0 && !mine.ContainsKey(ai))return -1;
                return r;
            }
            return -1;
        }
        void ForgetHover(){
            pointName=null;pointAI="";overHeading=false;accountOver=0;
            hover.Hide(this);hover.SetToolTip(this,"");Cursor=Cursors.Default;Invalidate();
        }
        // A periodic refresh must not clear the explanation under a stationary
        // pointer, or carry the old slot's figures across a layout change.
        void RefreshAccountHint(){
            if(accountOver==0)return;
            string ai;
            if(AccountHit(accountPointer,out ai)!=accountOver || ai!=pointAI){ForgetHover();return;}
            string text=AccountHint(accountOver,ai);
            if(text!=hover.GetToolTip(this))hover.SetToolTip(this,text);
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);string ai;bool heading;
            int account=AccountHit(e.Location,out ai);
            if(account>0){
                accountPointer=e.Location;
                if(accountOver==account && pointAI==ai)return;
                ForgetHover();accountOver=account;pointAI=ai;Cursor=Cursors.Hand;
                hover.SetToolTip(this,AccountHint(account,ai));return;
            }
            int r=Hit(e.Location,out ai,out heading);
            string name=r<0?null:At(r);
            if(accountOver==0 && pointName==name && pointAI==ai && overHeading==heading)return;
            ForgetHover();pointName=name;pointAI=ai;overHeading=heading;
            Cursor=r>=0?Cursors.Hand:Cursors.Default;
            if(r<0)return;
            if(CreditHit((int)(e.Y/factor))){hover.SetToolTip(this,DuetSummary());return;}
            string hint=heading?"利用枠の詳細を確認":r==0?
                LocalFilter==ai?"クリックで絞り込みを解除":ai+" の作業で絞り込み":"メンバーの内訳を確認";
            hover.SetToolTip(this,ai=="" && r==0?hint:hint+"\n"+Caption(name,ai,true));
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);ForgetHover();}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        void OpenCell(){
            if(Masked)return;
            if(Matrix && focusName=="" && (accountFocus>1 || LoginCell(accountFocus,focusAI))){OpenAccount(accountFocus,focusAI);return;}
            if(Details==null)return;
            ForgetHover();Details(focusName,focusAI);
        }
        protected override void OnMouseClick(MouseEventArgs e){
            base.OnMouseClick(e);
            if(e.Button!=MouseButtons.Left)return;
            string ai;bool heading;
            int account=AccountHit(e.Location,out ai);
            if(account>0){
                Focus();focusName="";accountFocus=account;focusAI=ai;Describe();Invalidate();
                if(account>1 || LoginCell(account,ai))OpenAccount(account,ai);
                else if(ai=="")OpenCell();
                else if(FilterLocal!=null)FilterLocal(ai);
                return;
            }
            int r=Hit(e.Location,out ai,out heading);
            if(r<0)return;
            if(CreditHit((int)(e.Y/factor)) || (heading && r==0)){
                ForgetHover();if(!Masked && Details!=null)Details("",ai);return;
            }
            accountFocus=1;
            Focus();focusName=At(r);focusAI=ai;Describe();Invalidate();
            if(r==0 && !heading){if(FilterLocal!=null)FilterLocal(ai);}
            else OpenCell();
        }
        protected override bool IsInputKey(Keys key){
            switch(key & Keys.KeyCode){case Keys.Up:case Keys.Down:case Keys.Right:case Keys.Left:return true;}
            return base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e){
            base.OnKeyDown(e);
            if(e.KeyCode==Keys.Enter){OpenCell();e.Handled=true;return;}
            if(Matrix && AccountKeys(e))return;
            if(Matrix && focusName=="" && focusAI=="Muse" && e.KeyCode==Keys.Space){
                OpenAccount(accountFocus,focusAI);e.Handled=true;return;
            }
            if(e.KeyCode==Keys.Space && focusName=="" && focusAI!="" && mine.ContainsKey(focusAI)){
                if(FilterLocal!=null)FilterLocal(focusAI);e.Handled=true;return;
            }
            int c=focusAI==""?Page*ColumnsPerPage-(e.KeyCode==Keys.Right?1:0):Sources.IndexOf(focusAI),r=shown.FindIndex(p=>p.Name==focusName)+1;
            switch(e.KeyCode){
                case Keys.Left:c--;break;
                case Keys.Right:c++;break;
                case Keys.Up:r--;break;
                case Keys.Down:r++;break;
                default:return;
            }
            e.Handled=true;ForgetHover();
            r=Math.Max(0,Math.Min(r,shown.Count));
            c=Math.Max(0,Math.Min(c,Sources.Count-1));if(c>=Sources.Count)return;
            if(r>0 && r<=scroll.Value)scroll.Value=r-1;
            if(r>scroll.Value+slots-1)scroll.Value=r-slots+1;
            focusName=r==0?"":shown[r-1].Name;
            focusAI=Sources[c];Page=c/ColumnsPerPage;
            if(Changed!=null)Changed();Describe();Invalidate();
        }
        protected override void OnMouseWheel(MouseEventArgs e){
            if(Matrix && visibleAccounts<9 && e.Y<D(SelfBottom)){
                ownScroll.Value=Math.Max(0,Math.Min(9-visibleAccounts,ownScroll.Value-Math.Sign(e.Delta)));
            }else if(shown.Count>=slots && slots>1)scroll.Value=Math.Max(0,Math.Min(shown.Count-slots+1,scroll.Value-Math.Sign(e.Delta)));
            base.OnMouseWheel(e);
        }
        protected override void Dispose(bool disposing){
            if(disposing){hover.Dispose();condensed.Dispose();small.Dispose();body.Dispose();strong.Dispose();number.Dispose();medium.Dispose();badgeText.Dispose();skyline.Dispose();}
            base.Dispose(disposing);
        }
    }
}
