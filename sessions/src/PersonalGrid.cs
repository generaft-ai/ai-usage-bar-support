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
            if(ai==DuetColumn || slot>1 || Account(1,ai)!=null)return true;
            var c=Pick("",ai);
            return Feeds.Sources.Contains(ai) && (c==null || !c.Quotas.Any(q=>q.Fresh(DateTime.UtcNow)));
        }
        string AccountHint(int slot,string ai){
            if(!Matrix)return "";
            if(ai==DuetColumn)return CreditHint(slot,DateTime.UtcNow);
            if(!OwnColumn(ai))return "メンバーだけが使っている AI です。";
            if(slot==1 && !LoginCell(slot,ai))return ai==""?"01  メインの全利用枠とリセット時刻を確認":Caption("",ai,true);
            var r=Account(slot,ai);
            string prefix="自分 "+slot.ToString("00")+"  /  "+RowTitle(slot)+(ai==""?"":"  /  "+ai);
            if(r==null)return prefix+"\nクリックしてログイン。ブラウザーで追加先を確認します。";
            if(slot==1)prefix+="\nこのログインは残量・使用率の表示用です。詳細・作業・共有はメインの接続を使います。";
            string lines=String.Join("\n",r.Quotas.Select(q=>q.Info));
            return prefix+"\n"+r.Status+(lines==""?"":"\n"+lines)+"\nクリックして登録を編集";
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
            primaryHeight=Math.Max(18,Math.Min(114,room-9*accountRow));
            int fixedHeight=head+primaryHeight+9*accountRow+duetHeight+3;
            int members=solo?0:Math.Min(shown.Count,Math.Max(1,(budget-fixedHeight)/41));
            row=members==0?44:Math.Max(41,Math.Min(49,(budget-fixedHeight)/members));
            slots=members+1;extra=fixedHeight-head-row;
            bool overflow=shown.Count>members;
            rosterWidth=width-(overflow?18:0);
            scroll.Visible=overflow;scroll.LargeChange=Math.Max(1,members);scroll.SmallChange=1;
            scroll.Maximum=Math.Max(0,shown.Count-1);
            scroll.Value=Math.Min(scroll.Value,Math.Max(0,shown.Count-members));
            scroll.SetBounds(D(width-18),D(SelfBottom),D(18),D(members*row));
            bodyY=head;estimateHeight=0;ownHeight=primaryHeight;limitHeight=0;
            period.Visible=true;
            int ph=(int)Math.Ceiling(period.PreferredHeight/factor);
            period.SetBounds(D(37),D(Math.Max(1,(head-ph)/2)),D(memberWidth-44),period.PreferredHeight);
            return BodyEnd+foot;
        }
        internal int AccountHit(Point p,out string ai){
            ai="";
            if(!Matrix)return 0;
            int x=(int)(p.X/factor),y=(int)(p.Y/factor);
            if(x<0 || x>=rosterWidth || y<head || y>=SelfBottom-3 || accountRow==0 || CreditHit(y))return 0;
            if(x>=memberWidth){
                if(CreditColumnHit(x))ai=DuetColumn;
                else for(int i=0;i<6;i++)if(x>=Step(i) && x<ColumnEnd(i)){ai=LabelFor(i);break;}
                if(ai=="" || !OwnColumn(ai))return 0;
            }
            return y<head+primaryHeight?1:2+(y-head-primaryHeight-duetHeight)/accountRow;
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
            focusName=peer>0?shown[peer-1].Name:"";focusAI=columns[c];
            if(peer>0 && focusAI==DuetColumn)focusAI="Claude Code";
            Page=(focusAI==DuetColumn?owner:Sources.IndexOf(focusAI))/6;
            if(Changed!=null)Changed();Describe();Invalidate();return true;
        }
        static string AccountTag(Quota q){
            string s=ReportScope(q);
            if(q.Provider=="Codex")return s;
            if(q.Provider=="Claude Code"){
                if(s=="Opus（全モデル共通 7日）")return "Opus 全体7日";
                if(s.StartsWith(Family+" 共通") || s.StartsWith("Fable/Mythos"))return "Fable/Mythos "+PeriodOf(q);
            }
            return Short(s.Replace("プラン枠  /  ","").Replace("セッション ",""));
        }
        // Small widths use explicit tags, never the position alone, to identify periods.
        static string MiniTag(string name){
            return name.Replace("Fable/Mythos","F/M").Replace("Opus 全体7日","Opus 共通").Replace("週間","週")
                .Replace("5時間","5h").Replace("月間","月").Replace("Gem ","G ").Replace(" 7日","週").Replace(" 5h","5h");
        }
        static int OrderInCell(Quota q){
            string t=Scope(q);
            if(q.Provider=="Claude Code" && (t=="全モデル 7日" || ModelOf(q)=="Opus"))return -1;
            int group=t.StartsWith("Claude/GPT ")?3:0;
            return group+(Fits(t,1)?0:Fits(t,2)?1:2);
        }
        void AccountGauge(Graphics g,Quota q,int x,int y,int w,int h,bool showBar){
            int bar=showBar && h>=20?3:0;
            var tone=StateTone(q,true);
            string name=AccountTag(q), value=Percent(q,Metric==1);
            int vw=TextWidth(g,value,skyline)+1;
            if(TextWidth(g,name,small)+vw+4>w)name=MiniTag(name);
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
        void AccountCell(Graphics g,int slot,string ai,int x,int y,int w,int h,DateTime now){
            int pad=w<118?5:9;int pos=x+pad,span=w-pad*2;
            bool main=slot==1;
            var src=Account(slot,ai);
            var c=main?Pick("",ai):null;
            bool hot=accountOver==slot && pointAI==ai;
            if(!OwnColumn(ai)){
                TextAt(g,"—",small,muted,x+w/2-6,y,18,h);return;
            }
            if(!main && src==null){
                string hint=hot?"＋ 追加":"＋";
                int tw=TextWidth(g,hint,skyline);
                TextAt(g,hint,skyline,hot?indigo:Color.FromArgb(191,199,219),x+(w-tw)/2,y,tw+2,h);
                return;
            }
            var all=src!=null?src.Quotas:c==null?new List<Quota>():c.Quotas;
            var limits=DisplayMeters(all.Where(q=>Match(q) && q.Fresh(now)));
            if(limits.Count==0){
                if(main && src==null && ai=="Sakana" && last!=null){
                    var old=SakanaLink.Recent(last.SakanaLast,now).Where(Match).OrderBy(q=>q.Remaining).FirstOrDefault();
                    if(old!=null){
                        TextAt(g,"前回 "+AccountTag(old)+" "+Percent(old,Metric==1),small,muted,pos,y,span,h>=38?h-18:h);
                        if(h>=38)TextAt(g,"現在は未確認",small,muted,pos,y+h/2,span,18);
                        return;
                    }
                }
                string caption=all.Any(q=>q.Fresh(now))?"対象外":src==null?Feeds.Sources.Contains(ai)?"＋ ログイン":"未取得":src.Status=="確認中"?"確認中":
                    src.Status=="期限切れ"?"期限切れ":(src.Status??"").Contains("待って")?"記録待ち":(src.Status??"").Contains("ログイン")?"再ログイン":"要確認";
                TextAt(g,caption,small,caption=="要確認"?amber:muted,pos,y,span,h);
                return;
            }
            if(main && h>=Math.Max(64,Math.Min(4,limits.Count)*21+20)){
                var first=limits.OrderBy(q=>q.Remaining).First();
                h-=19;
                int stampY=y+h;
                string when=first.ResetUtc==DateTime.MinValue?"観測 "+Time(first.Utc):"更新 "+Time(first.ResetUtc);
                if(ai=="Codex" && first.ResetUtc!=DateTime.MinValue){
                    string time=Time(first.ResetUtc);
                    string title=limits.Count==1?"リセット予定":AccountTag(first)+" リセット";
                    when="リセット "+time;
                    if((limits.Count>1 || TextWidth(g,when,small)>span) && h>=limits.Count*21+22){
                        h-=18;
                        if(TextWidth(g,title,small)>span)title=MiniTag(title);
                        TextAt(g,title,small,muted,pos,y+h,span,18);
                        when=time;
                    }
                    else if(TextWidth(g,when,small)>span)when="更新 "+time;
                }
                string prediction=src==null?Desk.Estimate(first):"";
                if(stampY==y+h && prediction.StartsWith("あと") && TextWidth(g,prediction+"   "+when,small)<=span)when=prediction+"   "+when;
                TextAt(g,when,small,muted,pos,stampY,span,18);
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
                AccountGauge(g,q,pos,y+(i-1)*height,span-(marker?22:0),height,main);
                if(marker)TextAt(g,"+"+more,small,indigo,pos+span-21,y+(i-1)*height,21,height,true);
            }
        }
        void PaintAccounts(Graphics g,DateTime now){
            int width=rosterWidth,height=SelfBottom-3;
            Box(g,0,0,width,height,10,Color.White,line);
            var soft=Color.FromArgb(246,248,253);
            Box(g,1,1,width-2,head-1,9,soft,Color.Empty);
            TextAt(g,"期間",small,muted,7,0,29,head);
            if(CreditWidth>0)CreditHeader(g);
            for(int j=0;j<6;j++){
                string ai=LabelFor(j);if(ai=="")continue;
                int x=Step(j),w=ColumnEnd(j)-x;
                bool selected=LocalFilter==ai || (overHeading && pointAI==ai);
                if(selected)Box(g,x+1,2,w-2,head-4,7,tint,Color.Empty);
                int icon=head>=34?23:20;
                Badge(g,ai,x+5,(head-icon)/2,icon);
                int label=w-icon-15;
                var f=TextWidth(g,ai,strong)<=label?strong:skyline;
                string display=TextWidth(g,ai,f)<=label?ai:ai=="Claude Code"?"Claude":ai=="Antigravity"?"Antigrav.":ai;
                TextAt(g,display,f,selected?indigo:ink,x+icon+10,0,label,head);
            }
            int y=head;
            int first=NextSlot();
            for(int i=1;i<=10;i++){
                int h=i==1?primaryHeight:accountRow;
                bool hot=accountOver==i,has=Occupied(i);
                bool firstEmpty=!has && i==first && !accountError;
                bool focus=Focused && focusName=="" && accountFocus==i;
                if(hot || i==1 || i%2==1)
                    Box(g,1,y,width-2,h,2,hot?tint:i==1?Color.FromArgb(244,245,255):Color.FromArgb(250,251,254),Color.Empty);
                Divider(g,1,y,width-2);
                int chip=Math.Min(22,h-2);
                if(has || hot)Box(g,7,y+(h-chip)/2,25,chip,6,i==1?indigo:tint,Color.Empty);
                TextAt(g,i.ToString("00"),skyline,i==1?Color.White:has?indigo:muted,12,y,24,h);
                string name=firstEmpty?"＋ 追加する":RowTitle(i);
                if(!has && hot)name="＋ 追加する";
                int line2=i==1 && h>=40?18:0;
                TextAt(g,name,has?skyline:small,firstEmpty || hot?indigo:has?ink:muted,38,y,memberWidth-42,h-line2);
                if(line2>0)TextAt(g,"全枠の詳細",small,indigo,38,y+h/2+2,memberWidth-39,line2);
                for(int j=0;j<6;j++){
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
                for(int j=0;j<6;j++)if(LabelFor(j)!="")g.DrawLine(pen,D(Step(j)),D(4),D(Step(j)),D(height-3));
                if(CreditWidth>0)g.DrawLine(pen,D(CreditLeft),D(4),D(CreditLeft),D(height-3));
            }
        }
    }
}
