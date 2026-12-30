using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class FinanceCalendar:ShareForm
    {
        sealed class Event
        {
            internal string AI,Type,Origin;
            internal DateTime Day;
        }
        readonly List<SpendLine> lines;
        readonly MonthCalendar view;
        readonly DataGridView agenda;
        readonly DateTimePicker due,by;
        readonly ComboBox target,cycle;
        readonly CheckBox ignore,average;
        readonly Label heading,hint;
        readonly DateTime start;
        bool busy;
        internal FinanceSettings Saved;
        internal FinanceCalendar(List<SpendLine> data,DateTime month,FinanceSettings settings,string focus):base("更新カレンダー  |  AI Usage Bar Sessions",863,672)
        {
            Saved=settings;lines=data;start=month;
            L("更新カレンダー",22,13,201,38,Heading);
            heading=L("",237,17,602,30,Strong);
            view=Add(new MonthCalendar{MaxSelectionCount=1,ShowTodayCircle=true,MinDate=new DateTime(1970,1,1)},22,68,263,211,"更新・解約期限のカレンダー");
            view.SetDate(start.AddMonths(1));
            int left=Math.Max(284,(int)Math.Ceiling(view.Right/ScaleBy)+16);
            agenda=Table("登録済みの日付と推定",left,65,842-left,211,
                new[]{"日付","AI","種類","根拠"},new[]{116,120,100,0});
            agenda.ShowCellToolTips=true;
            L("太字の日に予定があります。領収書の推定は対象月と前月に同額の支払いが 1 件ずつある場合のみ。解約期限は自分で登録します。",22,282,818,52);
            L("対象 AI",22,341,222,27,Strong);L("更新日",253,341,181,27,Strong);
            L("繰り返し",453,341,150,27,Strong);L("解約期限（1 回）",644,341,195,27,Strong);
            target=Combo("AI",22,375,215);target.Items.AddRange(lines.Select(x=>x.Entry.Provider).Distinct().ToArray());
            due=Picker("更新日",253);by=Picker("解約期限",644);
            cycle=Combo("更新周期",453,375,170);cycle.Items.AddRange(new[]{"1 回","毎月","毎年"});
            ignore=Add(new CheckBox{Text="この AI の支払予測と日付推定をオフにする（解約済み・単発購入など）"},22,418,811,29);
            average=Add(new CheckBox{Text="過去の平均で予測する（同じプラン・通貨で月末を過ぎた連続 2 ～ 3 か月）"},22,450,811,29);
            ignore.CheckedChanged+=delegate{average.Enabled=!ignore.Checked;};
            L("固定費が登録済みなら従量の申告額を平均し、未登録なら月 1 件の領収書を平均します。条件外は通常の予測に戻ります。",22,480,817,43);
            hint=L("",22,526,814,30,Strong);
            L("登録日はこの PC だけに保存します。日付のチェックを外すと登録を解除します。契約の変更や解約操作は行いません。",22,558,815,34);
            B("登録をリセット",22,610,154,()=>Save(true));
            B("閉じる",537,610,122,Close);
            B("この AI を保存",670,610,169,()=>Save(false),true);
            target.SelectedIndexChanged+=delegate{Fill();};
            due.ValueChanged+=delegate{cycle.Enabled=due.Checked;};
            agenda.CellClick+=delegate(object sender,DataGridViewCellEventArgs e){
                if(e.RowIndex<0 || busy)return;
                var x=(Event)agenda.Rows[e.RowIndex].Tag;
                target.SelectedItem=x.AI;view.SetDate(x.Day);
            };
            view.DateSelected+=delegate{
                if(busy)return;
                foreach(DataGridViewRow row in agenda.Rows){
                    var x=(Event)row.Tag;
                    if(x.Day!=view.SelectionStart.Date)continue;
                    agenda.CurrentCell=row.Cells[0];target.SelectedItem=x.AI;break;
                }
            };
            if(target.Items.Count>0)target.SelectedIndex=focus!=null && target.Items.Contains(focus)?target.Items.IndexOf(focus):0;
            Shown+=delegate{RefreshDates();};
        }
        DateTimePicker Picker(string label,int left)
        {
            return Add(new DateTimePicker{Format=DateTimePickerFormat.Short,MinDate=new DateTime(1970,1,1),MaxDate=new DateTime(9997,12,31),ShowCheckBox=true},left,375,183,29,label);
        }
        void Fill()
        {
            var x=Saved.Dates.FirstOrDefault(r=>r.AI==target.Text)??new Renewal();
            var line=lines.FirstOrDefault(r=>r.Entry.Provider==target.Text);
            due.Value=Renewal.Parse(x.Day)??(line==null?null:line.RenewalDay)??DateTime.Today;
            due.Checked=x.Day!="";
            by.Value=Renewal.Parse(x.Deadline)??due.Value;by.Checked=x.Deadline!="";
            cycle.SelectedIndex=x.Every==12?2:x.Every==1?1:0;cycle.Enabled=due.Checked;
            ignore.Checked=x.Ignore;
            average.Checked=x.Average;average.Enabled=!ignore.Checked;
            hint.Text=x.Day=="" && !x.Ignore && line!=null && line.Upcoming.StartsWith("推定")?
                "推定 "+Renewal.Format(line.RenewalDay)+"   変更する場合は更新日にチェックを入れてください。":
                x.AI==""?"「この AI を保存」で反映します。":"登録済み   /   "+x.AI;
        }
        void RefreshDates()
        {
            busy=true;
            var events=new List<Event>();
            foreach(var r in Saved.Dates){
                var cancel=Renewal.Parse(r.Deadline);
                if(cancel.HasValue)events.Add(new Event{AI=r.AI,Day=cancel.Value,Type="解約期限",Origin="本人登録"});
                if(r.Day=="")continue;
                DateTime first=Renewal.Parse(r.Day).Value;
                if(r.Every==0)events.Add(new Event{AI=r.AI,Day=first,Type="更新日",Origin="本人登録"});
                else{
                    DateTime from=first>start?first:start;
                    DateTime? next=r.Next(from);
                    int count=r.Every==12?2:13;
                    for(int i=0;i<count && next.HasValue && next.Value.Year<=9997;i++){
                        events.Add(new Event{AI=r.AI,Day=next.Value,Type="更新日",Origin=r.Every==1?"本人登録・毎月":"本人登録・毎年"});
                        next=r.Next(next.Value.AddDays(1));
                    }
                }
            }
            foreach(var line in lines.Where(x=>x.RenewalDay.HasValue && x.Upcoming.StartsWith("推定"))){
                if(!Saved.Dates.Any(r=>r.AI==line.Entry.Provider && (r.Day!="" || r.Ignore)))
                    events.Add(new Event{AI=line.Entry.Provider,Day=line.RenewalDay.Value,Type="更新候補",Origin="領収書から推定"});
            }
            view.BoldedDates=events.Select(e=>e.Day).Distinct().ToArray();view.UpdateBoldedDates();
            agenda.Rows.Clear();
            foreach(var x in events.OrderBy(e=>e.Day).ThenBy(e=>e.AI)){
                var row=agenda.Rows[agenda.Rows.Add(Renewal.Format(x.Day),x.AI,x.Type,x.Origin)];
                row.Tag=x;if(x.Type=="解約期限")row.Cells[2].Style.ForeColor=System.Drawing.Color.FromArgb(157,66,29);
            }
            heading.Text=events.Count==0?"日付の登録はまだありません":"登録・推定 "+events.Count+" 件   ／   "+start.ToString("yyyy年M月")+" からの更新と解約期限";
            var match=agenda.Rows.Cast<DataGridViewRow>().FirstOrDefault(row=>((Event)row.Tag).AI==target.Text && ((Event)row.Tag).Day>=start);
            if(match!=null){agenda.CurrentCell=match.Cells[0];view.SetDate(((Event)match.Tag).Day);}
            busy=false;
        }
        void Save(bool reset)
        {
            if(target.SelectedIndex<0)return;
            var next=Saved.Copy();next.Dates.RemoveAll(x=>x.AI==target.Text);
            if(reset && !Confirm(target.Text+" の登録日・予測設定を削除しますか？"))return;
            if(!reset && (due.Checked || by.Checked || ignore.Checked || average.Checked)){
                next.Dates.Add(new Renewal{AI=target.Text,Day=due.Checked?Renewal.Format(due.Value):"",
                    Deadline=by.Checked?Renewal.Format(by.Value):"",Every=due.Checked?(cycle.SelectedIndex==2?12:cycle.SelectedIndex):0,Ignore=ignore.Checked,Average=average.Checked});
            }
            try{
                next.Save(Feeds.Root);Saved=next;
                Fill();RefreshDates();hint.Text=target.Text+" の設定を保存しました。";
            }catch{Warn("日付を保存できません。");}
        }
    }
}
