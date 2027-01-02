using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    // A group is a presentation aid. Its children are always the original observations.
    // No group has a percentage, reset time or history key of its own.
    internal sealed partial class TeamGrid
    {
        internal sealed class MeterGroup
        {
            internal string Name;
            internal List<Quota> Values=new List<Quota>();
            internal MeterGroup(string name){Name=name;}
        }
        internal const string Family="Fable / Mythos";
        static readonly Regex ModelLimit=new Regex(
            @"\A(Opus|Fable/Mythos|Fable|Mythos)(?: [0-9]+(?:\.[0-9]+)?)?(?: (?:5時間|日間|週間|7日|月間))?\z",RegexOptions.CultureInvariant);
        internal static string ModelOf(Quota q){
            if(q.Provider!="Claude Code")return "";
            return ModelLimit.Match(q.Label??"").Groups[1].Value;
        }
        static string Category(Quota q){
            string s=q.Label??"";
            if(q.Provider=="Claude Code"){
                string model=ModelOf(q);
                if(model=="Opus")return "Opus";
                if(model!="")return Family;
                if(Scope(q)=="全モデル 7日" || s=="5時間")return "Opus";
            }
            if(q.Provider=="Antigravity"){
                if(s.StartsWith("Gemini ",StringComparison.Ordinal))return "Gemini";
                if(s.StartsWith("Claude/GPT ",StringComparison.Ordinal))return "Claude/GPT";
            }
            if(q.Provider=="Sakana" && (s=="5時間" || s=="週間") &&
                ((q.Detail??"").StartsWith("Sakana AI Console",StringComparison.Ordinal) ||
                 (q.Detail??"").StartsWith("Sakana API",StringComparison.Ordinal) || q.Detail=="自動共有"))return "プラン枠";
            return "";
        }
        static bool SharedFamily(Quota q){
            var key=ModelOf(q);
            string detail=q.Detail??"";
            return key!="" && key!="Opus" && (key==Allowance.JointClaudeScope ||
                detail=="自動共有" || detail.StartsWith("Claude Code /usage",StringComparison.Ordinal) || ClaudeWeb.IsWeb(q));
        }
        static string PeriodOf(Quota q){
            string s=Scope(q);
            if(Fits(s,2))return "7日";
            if(Fits(s,1))return "5時間";
            if(Fits(s,3))return "月間";
            return s.EndsWith("日間",StringComparison.Ordinal)?"日間":"";
        }
        // Keep one observation per shared period. Never sum two percentages or
        // manufacture an independent Mythos balance from the Fable observation.
        internal static List<Quota> DisplayMeters(IEnumerable<Quota> source){
            var all=source.ToList();
            // Older custom sources can also be named Muse. Prefer a current
            // app reading here without altering what the user chose to share.
            var now=DateTime.UtcNow;
            if(all.Any(q=>q.LocalMeter && q.Fresh(now)))
                all.RemoveAll(q=>q.Provider=="Muse" && !q.LocalMeter);
            var aliases=all.Where(q=>SharedFamily(q) && PeriodOf(q)!="").ToList();
            if(aliases.Count<2)return all;
            foreach(var period in aliases.GroupBy(PeriodOf)){
                var ordered=period.OrderByDescending(q=>Current(q,true,now)).ThenByDescending(q=>q.Utc)
                    .ThenBy(q=>ModelOf(q)==Allowance.JointClaudeScope?0:ModelOf(q)=="Fable"?1:2).ToList();
                foreach(var q in ordered.Skip(1))all.Remove(q);
            }
            return all;
        }
        // Keep the factual scope in details, including when only a shared limit was observed.
        internal static string ReportScope(Quota q){
            string s=Scope(q),category=Category(q);
            if(category=="プラン枠")return "プラン枠  /  "+s;
            if(category=="Opus" && s=="全モデル 7日")return "Opus（全モデル共通 7日）";
            if(category=="Opus" && s=="5時間")return "セッション 5時間";
            if(SharedFamily(q))return Family+" 共通 "+PeriodOf(q);
            return s;
        }
        internal static List<MeterGroup> GroupMeters(string provider,List<Quota> windows,bool includeMissing){
            var groups=new List<MeterGroup>();
            bool claude=provider=="Claude Code";
            if(!claude && provider!="Antigravity" && provider!="Sakana")return groups;
            if(windows.Count==0 && !includeMissing)return groups;
            if(claude){
                groups.Add(new MeterGroup("Opus"));
                groups.Add(new MeterGroup(Family));
            }else if(provider=="Antigravity"){
                groups.Add(new MeterGroup("Gemini"));
                groups.Add(new MeterGroup("Claude/GPT"));
            }else groups.Add(new MeterGroup("プラン枠"));
            var other=new MeterGroup("その他");
            foreach(var q in windows){
                var key=Category(q);
                var target=groups.FirstOrDefault(g=>g.Name==key)??other;
                target.Values.Add(q);
            }
            if(windows.Count>0 && other.Values.Count==windows.Count)return new List<MeterGroup>();
            if(!includeMissing || provider=="Antigravity" || other.Values.Count!=0)groups.RemoveAll(g=>g.Values.Count==0);
            if(other.Values.Count>0)groups.Add(other);
            foreach(var g in groups){
                g.Values=g.Values.OrderBy(q=>ModelOf(q)=="Opus"?0:ModelOf(q)=="Mythos"?2:1)
                    .ThenBy(q=>Fits(Scope(q),1)?0:1).ThenBy(q=>q.Label,StringComparer.Ordinal).ToList();
            }
            return groups;
        }
        // If several scopes compete for the limited space, keep at least one per
        // group, prefer current limits with the least left, then restore stable order.
        internal static List<MeterGroup> CardMeters(string ai,List<Quota> windows,bool missing,DateTime now){
            var groups=GroupMeters(ai,windows,missing);
            int budget=7-groups.Count;
            if(groups.Sum(g=>Math.Max(1,g.Values.Count))<=budget)return groups;
            var keep=new HashSet<Quota>();
            var byRisk=windows.OrderByDescending(q=>Current(q,true,now)).ThenBy(q=>q.Remaining).ToList();
            foreach(var group in groups){
                if(group.Values.Count==0)budget--;
                else keep.Add(byRisk.First(group.Values.Contains));
            }
            foreach(var q in byRisk)if(keep.Count<budget)keep.Add(q);
            foreach(var group in groups)group.Values.RemoveAll(q=>!keep.Contains(q));
            return groups;
        }
        List<MeterGroup> Groups(MemberCell cell,DateTime now){
            if(cell==null || Metric>=2)return new List<MeterGroup>();
            return CardMeters(cell.Provider,cell.Quotas.Where(Match).ToList(),period.SelectedIndex==0,now);
        }
        static int GroupLines(List<MeterGroup> groups){
            return groups.Sum(g=>1+Math.Max(1,g.Values.Count));
        }
        // Insert one personal-only column after Claude. Logical provider indexes
        // stay the same, including paging, member headers and existing filters.
        int CreditAfter{get{
            int i=Sources.IndexOf("Claude Code")-Page*ColumnsPerPage;
            return Matrix && i>=0 && i<ColumnsPerPage?i:-1;
        }}
        int CreditWidth{get{return CreditAfter<0?0:Math.Max(104,Math.Min(164,(rosterWidth-memberWidth)*12/100));}}
        int CreditLeft{get{return Step(CreditAfter+1)-CreditWidth;}}
        bool CreditColumnHit(int x){return CreditWidth>0 && x>=CreditLeft && x<CreditLeft+CreditWidth;}
        int ColumnEnd(int i){return Step(i+1)-(i==CreditAfter?CreditWidth:0);}
        int ColumnStep(int i){
            int available=rosterWidth-memberWidth-CreditWidth;
            int total=0,before=0;
            for(int j=0;j<ColumnsPerPage;j++){
                string ai=LabelFor(j);
                int weight=ai=="Claude Code"?134:ai=="Antigravity" || ai=="Sakana"?110:
                    ai=="Codex" || ai=="Muse"?104:ai=="Grok" || ai=="Kimi"?87:92;
                if(j<i)before+=weight;
                total+=weight;
            }
            // Reserve a whole line for the shared family name. Account and
            // member rows must keep identical boundaries as members come and go.
            int offset=available*before/total;
            int claude=CreditAfter;
            if(claude>=0 && available*134/total<92 && available>92){
                int fixedWidth=i>claude?92:0;
                offset=fixedWidth+(available-92)*(before-(i>claude?134:0))/(total-134);
            }
            return memberWidth+offset+(i>claude?CreditWidth:0);
        }
        static string TagInGroup(Quota q,string group){
            string label=Scope(q);
            if(group=="Gemini" || group=="Claude/GPT")return label.Substring(group.Length+1);
            if(SharedFamily(q))return "共通 "+PeriodOf(q);
            if(group=="Opus" && label=="5時間")return "セッション 5時間";
            return label;
        }
        string NarrowTag(Graphics g,string text,int width){
            if(TextWidth(g,text,small)<=width)return text;
            string shortTag=Short(text).Replace("セッション ","").Replace(" 7日"," 週");
            if(TextWidth(g,shortTag,small)<=width)return shortTag;
            shortTag=shortTag.Replace(" 週","週").Replace(" 5h","5h").Replace("全体週","全体7日");
            if(TextWidth(g,shortTag,small)<=width)return shortTag;
            return Regex.Replace(shortTag,@"^(Opus|Fable|Mythos) [0-9]+(?:\.[0-9]+)?","$1");
        }
        void MeterLine(Graphics g,int x,int y,int width,int height,string text,Quota q,bool fresh,bool bars){
            string amount=q==null?"—":Percent(q,Metric==1);
            if(!fresh && q!=null)text="過去 "+text;
            int field=TextWidth(g,amount,skyline)+3;
            int h=height-(bars?5:0);
            string caption=NarrowTag(g,text,width-field);
            if(q!=null && SharedFamily(q) && text.Contains("Mythos") && TextWidth(g,caption,small)>width-field)
                caption=(fresh?"":"過去 ")+"Fable/Mythos";
            if(TextWidth(g,caption,small)>width-field)caption=MiniTag(caption);
            TextAt(g,caption,TextWidth(g,caption,small)<=width-field?small:condensed,muted,x,y,width-field,h);
            TextAt(g,amount,skyline,q==null?muted:StateTone(q,fresh),x+width-field,y,field,h,true);
            if(bars)Bar(g,x,y+h,width,3,q,fresh);
        }
        void DualMeter(Graphics g,Quota q,string title,string period,int x,int y,int width,int height){
            int tw=TextWidth(g,title,skyline);
            if(tw+TextWidth(g,period,small)+3>width){
                period=period.Replace("全モデル ","全体 ").Replace("共通 ","");
                if(title==Family){title="Fable/Mythos";tw=TextWidth(g,title,skyline);}
            }
            TextAt(g,title,skyline,Mark(q.Provider),x,y,tw,18);
            TextAt(g,period,small,muted,x+tw+2,y,width-tw-2,18,true);
            bool used=Metric==1;
            string left=(used?"残り ":"使用 ")+Percent(q,!used);
            string right=(used?"使用 ":"残り ")+Percent(q,used);
            Font f=strong;
            int rightWidth=TextWidth(g,right,f);
            if(TextWidth(g,left,small)+rightWidth+4>width){f=skyline;rightWidth=TextWidth(g,right,f);}
            if(TextWidth(g,left,small)+rightWidth+3>width){left=left.Replace(" ","");right=right.Replace(" ","");rightWidth=TextWidth(g,right,f);}
            if(TextWidth(g,left,small)+rightWidth+3>width)left=Percent(q,!used);
            int h=height>=56?19:Math.Min(24,height-24);
            TextAt(g,left,small,muted,x,y+17,width-rightWidth-2,h);
            TextAt(g,right,f,StateTone(q,true),x+width-rightWidth,y+17,rightWidth,h,true);
            Bar(g,x,y+17+h,width,4,q,true);
            if(height>=56 && q.ResetUtc!=DateTime.MinValue)
                TextAt(g,q.ResetUtc.ToLocalTime().ToString("M/d (ddd) HH:mm",System.Globalization.CultureInfo.GetCultureInfo("ja-JP"))+" 更新",
                    small,muted,x,y+40,width,16);
        }
        void GroupCard(Graphics g,string ai,List<MeterGroup> groups,int x,int width,DateTime now){
            if(ai=="Sakana" && last!=null && groups.Count==1 && groups[0].Values.Count==0 && !Masked){
                var prior=SakanaLink.Recent(last.SakanaLast,now).Where(Match).ToList();
                if(prior.Count>0){
                    TextAt(g,"前回 "+Time(prior[0].Utc),skyline,Mark(ai),x,head,width,18);
                    int top=head+21;
                    foreach(var old in prior){
                        MeterLine(g,x,top,width,27,old.Label,old,true,false);
                        top+=27;
                    }
                    return;
                }
            }
            int lines=GroupLines(groups);
            int space=bodyY-head-4;
            int titles=groups.Count;
            int heading=compact?17:18;
            int gapY=space>=lines*18+8?5:1;
            int rows=lines-titles;
            int lineHeight=Math.Min(33,(space-titles*heading-(titles-1)*gapY)/rows);
            bool bars=lineHeight>=21;
            int y=head;
            if(ai=="Claude Code" && groups.Count==2 && groups[0].Name=="Opus" && groups[1].Name==Family &&
                groups.All(v=>v.Values.Count==1 && Current(v.Values[0],true,now)) && SharedFamily(groups[1].Values[0])){
                var a=groups[0].Values[0];var b=groups[1].Values[0];
                int block=(space-4)/2;
                DualMeter(g,a,"Opus",ModelOf(a)=="Opus"?"専用 "+PeriodOf(a):Scope(a),x,y,width,block);
                DualMeter(g,b,Family,"共通 "+PeriodOf(b),x,y+block+4,width,block);
                return;
            }
            foreach(var group in groups){
                string title=group.Name;
                int titleWidth=TextWidth(g,title,skyline);
                if(titleWidth>width && title==Family){title="Fable/Mythos";titleWidth=TextWidth(g,title,skyline);}
                TextAt(g,title,skyline,Mark(ai),x,y,width,heading);
                if(width-titleWidth>15)Divider(g,x+titleWidth+6,y+heading/2,width-titleWidth-6);
                y+=heading;
                if(group.Values.Count==0){
                    if(ai=="Sakana"){
                        TextAt(g,"5時間 ・ 週間",small,muted,x,y,width,17);
                        TextAt(g,"未取得",skyline,muted,x,y+19,width,18);
                    }else TextAt(g,"未取得",small,muted,x,y,width,lineHeight);
                    y+=lineHeight;
                }else foreach(var q in group.Values){
                    MeterLine(g,x,y,width,lineHeight,TagInGroup(q,group.Name),q,Current(q,true,now),bars);
                    y+=lineHeight;
                }
                y+=gapY;
            }
            if(ai=="Sakana" && y+16<=bodyY && groups.Count==1 && groups[0].Name=="プラン枠" && groups[0].Values.Count>0){
                var q=groups[0].Values[0];
                TextAt(g,((q.Detail??"").StartsWith("Sakana API")?"API ":"画面 ")+Time(q.Utc),small,muted,x,y,width,16);
            }
        }
        static bool ValidCredit(DuetCredits d,DateTime now){
            return d!=null && d.Visible(now) && d.Limit>0 && (d.DayLimit>0 || d.WebProfile && d.DayLimit==0) &&
                d.Used>=0 && d.Used<=d.Limit && d.DayUsed>=0 && d.DayUsed<=d.DayLimit;
        }
        string CreditHint(int slot,DateTime now){
            if(!Matrix)return "";
            string text="自分 "+slot.ToString("00")+"  /  "+RowTitle(slot)+"  /  Duet クレジット\n";
            var cell=Credit(slot);
            if(cell==null)return text+"クリックしてこの行の Claude アカウントを連携します。";
            var d=cell.Value;
            if(!ValidCredit(d,now))return text+(d!=null?"期限切れ":String.IsNullOrWhiteSpace(cell.Status)?"取得待ち":cell.Status)+"\nクリックして設定を確認";
            if(d.Previous && !String.IsNullOrWhiteSpace(cell.Status) && cell.Status!="自動更新")text+=cell.Status+"\n";
            return text+(d.Previous?"前回の記録　":"確認　")+Time(d.Seen)+
                "\n週間    残り "+DuetCredits.Amount(d.Limit-d.Used)+"    使用 "+DuetCredits.Amount(d.Used)+" / "+DuetCredits.Amount(d.Limit)+"    "+d.Reset+" 更新"+
                (d.DayLimit==0?"\n24時間枠の表示なし":"\n24時間  残り "+DuetCredits.Amount(d.DayLimit-d.DayUsed)+"    使用 "+DuetCredits.Amount(d.DayUsed)+" / "+DuetCredits.Amount(d.DayLimit)+"    "+d.DayReset+" 更新")+
                "\nクリックしてこの行の連携を確認";
        }
        void CenterCredit(Graphics g,string text,Font f,Color color,int x,int y,int width,int h){
            int pad=Math.Max(0,(width-TextWidth(g,text,f))/2);
            TextAt(g,text,f,color,x+pad,y,width-pad,h);
        }
        void CreditHeader(Graphics g){
            int x=CreditLeft,w=CreditWidth,half=w/2;
            Box(g,x+1,1,w-2,head-1,3,Color.FromArgb(255,244,235),Color.Empty);
            CenterCredit(g,Metric==1?"Duet 使用":"Duet 残り",skyline,Mark("Claude Code"),x,0,w,head/2+1);
            CenterCredit(g,"週間",small,muted,x,head/2,half,head-head/2);
            CenterCredit(g,"24時間",small,muted,x+half,head/2,w-half,head-head/2);
        }
        void CompactCredit(Graphics g,int x,int y,int w,int h,decimal used,decimal cap,bool previous){
            if(cap<=0){CenterCredit(g,"—",skyline,muted,x,y,w,h>=24?h-4:h);return;}
            decimal value=Metric==1?used:cap-used;
            string label=DuetCredits.Amount(value);
            if(TextWidth(g,label,skyline)>w-2){
                var inv=System.Globalization.CultureInfo.InvariantCulture;
                decimal scale=value>=999950?1000000:value>=1000?1000:1;
                string unit=scale==1?"":scale==1000?"k":"M";
                label="≈$"+(value/scale).ToString("0.#",inv)+unit;
                if(TextWidth(g,label,skyline)>w-2)label=(value<1?"<$1":"≈$"+(value/scale).ToString("0",inv)+unit);
                if(unit!="" && TextWidth(g,label,skyline)>w-2)label=label.Substring(1);
            }
            decimal ratio=1-used/cap;
            var tone=previous?muted:ratio<=.15m?red:ratio<=.30m?amber:ink;
            int bar=h>=24?4:0;
            CenterCredit(g,label,skyline,tone,x,y,w,h-bar);
            if(bar==0)return;
            Box(g,x+5,y+h-5,w-10,3,2,line,Color.Empty);
            if(value>0)Box(g,x+5,y+h-5,Math.Max(2,(int)Math.Round((w-10)*(value/cap))),3,2,
                tone==ink?indigo:tone,Color.Empty);
        }
        // Resolve against the observation, not today's date. A missing daily
        // allowance must never inherit the weekly reset or a zero date.
        internal static DateTime CreditReset(DuetCredits credit,bool daily){
            if(credit==null || (daily?credit.DayLimit:credit.Limit)<=0)return DateTime.MinValue;
            var reset=DuetHistory.ResetAt(daily?credit.DayReset:credit.Reset,credit.Seen);
            return reset>credit.Seen?reset.ToLocalTime():DateTime.MinValue;
        }
        void CreditDates(Graphics g,DuetCredits d,int x,int y,int width){
            for(int i=0;i<2;i++){
                int offset=i*width/2,span=(i+1)*width/2-offset;
                var date=CreditReset(d,i==1);
                if(date==DateTime.MinValue)continue;
                CenterCredit(g,date.ToString("M/d",Activity.Iso),small,muted,x+offset,y,span,16);
                CenterCredit(g,date.ToString("HH:mm",Activity.Iso),small,muted,x+offset,y+16,span,16);
            }
        }
        void CreditCell(Graphics g,int slot,int y,int h,bool hot,bool focus,DateTime now){
            int x=CreditLeft,w=CreditWidth,half=w/2;
            var cell=Credit(slot);
            var d=cell==null?null:cell.Value;
            Box(g,x+1,y+1,w-2,h-1,hot || focus?5:1,hot || focus?tint:Color.FromArgb(255,250,245),focus?indigo:Color.Empty);
            if(!ValidCredit(d,now)){
                string status=cell==null?"":cell.Status??"";
                string text=cell==null?"＋ 連携":d!=null?"期限切れ":status.Contains("再連携")?"再連携":
                    status.Contains("ログイン")?"再ログイン":status.Contains("確認して") || status.Contains("できません")?"要確認":"取得待ち";
                CenterCredit(g,text,cell==null?small:skyline,cell==null?indigo:muted,x,y,w,h);
                return;
            }
            int valueHeight=Math.Min(34,h);
            bool stamp=h>=57;
            if(d.Previous && !stamp){
                int tag=TextWidth(g,"前回",small)+3;
                CenterCredit(g,"前回",small,amber,x,y,tag,h);
                x+=tag;w-=tag;half=w/2;
            }
            bool clocks=slot==1 && h>=90 && CreditReset(d,false)!=DateTime.MinValue;
            int top=y+(h-valueHeight-(stamp?18:0)-(clocks?32:0))/2;
            CompactCredit(g,x,top,half,valueHeight,d.Used,d.Limit,d.Previous);
            CompactCredit(g,x+half,top,w-half,valueHeight,d.DayUsed,d.DayLimit,d.Previous);
            using(var brush=new SolidBrush(line))g.FillRectangle(brush,D(x+half),D(top+3),Math.Max(1,D(1)),D(valueHeight-6));
            if(clocks){
                CreditDates(g,d,x,top+valueHeight,w);
                top+=32;
            }
            if(stamp)CenterCredit(g,(d.Previous?"前回 ":"確認 ")+Time(d.Seen),small,muted,x,top+valueHeight,w,18);
        }
        string DuetSummary(){
            var d=last.Duet;
            if(!ValidCredit(d,DateTime.UtcNow))return "PC の Duet は取得待ちです。Claude アプリで「設定 → 使用量」を開くと、最小化しても確認できます。";
            return "PC の Duet クレジット（"+(d.Desktop?"Claude アプリ":"Web")+"・請求対象外）  "+Time(d.Seen)+
                (d.Previous?" の前回値。現在の残量は未確認です。":" 画面を確認。サービス側の更新時刻は不明です。")+"\n週間  "+
                DuetCredits.Amount(d.Used)+" / "+DuetCredits.Amount(d.Limit)+" 使用　"+d.Reset+" 更新"+
                (d.DayLimit==0?"\n24時間枠の表示なし":"\n24時間  "+DuetCredits.Amount(d.DayUsed)+" / "+DuetCredits.Amount(d.DayLimit)+" 使用　"+d.DayReset+" 更新");
        }
        void DrawDuet(Graphics g){
            int y=CreditTop+(Matrix?0:3),h=duetHeight-(Matrix?0:4);
            Box(g,0,y,rosterWidth,h,Matrix?1:8,Color.FromArgb(255,248,240),Color.FromArgb(244,221,201));
            var d=last.Duet;
            if(!ValidCredit(d,DateTime.UtcNow)){
                TextAt(g,"PC の Duet",skyline,Mark("Claude Code"),10,y,memberWidth-12,h);
                TextAt(g,"週間・24時間　取得待ち　　Claude の「設定 → 使用量」を開くと自動更新します。最小化できます。",small,muted,memberWidth,y,rosterWidth-memberWidth-8,h);
                return;
            }
            string subtitle=d.Source+" "+Time(d.Seen);
            if(d.Previous && TextWidth(g,subtitle,small)>memberWidth-12)subtitle="前回 "+d.Seen.ToLocalTime().ToString("HH:mm");
            if(h<32){
                TextAt(g,"PC の Duet  "+(d.Previous?"前回 ":"")+Time(d.Seen),skyline,Mark("Claude Code"),6,y,memberWidth-7,h);
            }else{
                TextAt(g,"PC の Duet",skyline,Mark("Claude Code"),10,y,memberWidth-12,h/2+1);
                TextAt(g,subtitle,small,d.Previous?Mark("Claude Code"):muted,10,y+h/2,memberWidth-12,h-h/2);
            }
            int width=(rosterWidth-memberWidth)/2;
            CreditLine(g,memberWidth,y,width,h,"週間",d.Used,d.Limit,d.Reset);
            CreditLine(g,memberWidth+width,y,width,h,"24時間",d.DayUsed,d.DayLimit,d.DayReset);
        }
        void CreditLine(Graphics g,int x,int y,int width,int h,string period,decimal used,decimal cap,string reset){
            if(cap<=0){TextAt(g,period+"枠の表示なし",small,muted,x+6,y,width-8,h);return;}
            int pad=width<345?4:10;
            int label=period=="週間"?32:46;
            bool spent=Metric==1;
            string amount=(spent?"使用 ":"残り ")+DuetCredits.Amount(spent?used:cap-used);
            string max=" / "+DuetCredits.Amount(cap);
            int right=x+width-pad;
            TextAt(g,period,skyline,ink,x+pad,y,label,h);
            x+=label+pad;
            int aw=TextWidth(g,amount,strong);
            TextAt(g,amount,strong,ink,x,y,aw+2,h);
            x+=aw;
            int mw=TextWidth(g,max,small);
            TextAt(g,max,small,muted,x,y,mw+2,h);
            x+=mw+8;
            string when=reset+" 更新";
            if(TextWidth(g,when,small)>right-x)when=reset;
            int tw=TextWidth(g,when,small);
            TextAt(g,when,small,muted,x,y,right-x,h,true);
            int bar=right-x-tw-11;
            if(bar>=28){
                Box(g,x,y+h/2-2,bar,5,3,line,Color.Empty);
                decimal count=spent?used:cap-used;
                if(count>0)Box(g,x,y+h/2-2,Math.Max(2,(int)Math.Round(bar*(count/cap))),5,3,indigo,Color.Empty);
            }
        }
        bool GroupMember(Graphics g,MemberCell c,int x,int y,int span,DateTime now){
            if(c==null || (c.Provider!="Claude Code" && c.Provider!="Sakana" && c.Provider!="Antigravity"))return false;
            var groups=GroupMeters(c.Provider,DisplayMeters(c.Quotas.Where(Match)),false);
            if(groups.Count==0)return false;
            var ordered=groups.SelectMany(group=>group.Values.OrderByDescending(q=>Current(q,false,now)).ThenBy(q=>q.Remaining)
                .Select((q,index)=>new{Q=q,Index=index})).OrderByDescending(v=>Current(v.Q,false,now))
                .ThenBy(v=>v.Index).ThenBy(v=>v.Q.Remaining).Take(2).Select(v=>v.Q).ToList();
            var shared=ordered.FirstOrDefault(SharedFamily);
            if(shared!=null && TextWidth(g,"Fable/Mythos "+PeriodOf(shared),small)+TextWidth(g,"100%",skyline)+4>span){
                // Keep both names visible and put the number on the following line.
                int top=y+5;
                var other=ordered.FirstOrDefault(q=>q!=shared);
                int h=(row-6)/(other==null?2:3);
                if(other!=null){
                    MeterLine(g,x,top,span,h,SharedFamily(other)?"共通 "+PeriodOf(other):Scope(other)=="全モデル 7日"?"Opus 週":Scope(other),other,Current(other,false,now),false);
                    top+=h;
                }
                TextAt(g,FamilyCaption(g,span),small,muted,x,top,span,h);
                MeterLine(g,x,top+h,span,h,PeriodOf(shared),shared,Current(shared,false,now),false);
                return true;
            }
            if(ordered.Count==1 && SharedFamily(ordered[0])){
                MeterLine(g,x,y+4,span,row-6,"Fable/Mythos "+PeriodOf(ordered[0]),ordered[0],Current(ordered[0],false,now),false);
                return true;
            }
            if(ordered.Count<2)return false;
            int half=(row-6)/2;
            foreach(var group in groups)foreach(var q in group.Values.Where(ordered.Contains)){
                string text=SharedFamily(q)?"Fable/Mythos "+PeriodOf(q):Scope(q)=="全モデル 7日"?"Opus 全体7日":Scope(q);
                MeterLine(g,x,y+5,span,half,text,q,Current(q,false,now),false);
                y+=half;
            }
            return true;
        }
    }
}
