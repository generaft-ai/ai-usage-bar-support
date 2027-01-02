using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions
{
    // The local ID and the reviewed, fixed label stay in DPAPI-protected settings.
    // Incoming or changed conversation titles are never followed automatically.
    internal sealed class ShareTask
    {
        public string Provider,LocalId,Label;
        public ShareTask(){}
        internal const int Limit=24;
        internal string Key { get {return Provider+"\n"+LocalId;} }
        static bool SafeId(string id)
        {
            return !String.IsNullOrWhiteSpace(id) && id.Length<=200 && !id.Any(Char.IsControl) &&
                !id.StartsWith("feed:",StringComparison.OrdinalIgnoreCase) &&
                !id.StartsWith("manual:",StringComparison.OrdinalIgnoreCase);
        }
        internal static bool Eligible(Snapshot snapshot,Row row)
        {
            return row!=null && Feeds.Sources.Contains(row.Provider) && SafeId(row.Id) && !snapshot.Children.Contains(row.Key)
                && row.Utc.Kind==DateTimeKind.Utc && row.Utc.Year>=1970 && row.Utc<=DateTime.UtcNow.AddMinutes(2);
        }
        internal static bool SafeLabel(string label,string provider)
        {
            return !String.IsNullOrWhiteSpace(label) && label.Length<=160 && label==Feeds.Clean(label,160) &&
                Sharing.CheckBase(new PromptItem{Kind="task",Text=label,Provider=provider,Utc=DateTime.UtcNow})=="";
        }
        internal static bool IsSummary(PromptItem p)
        {
            return p!=null && p.Kind=="task" && p.Text!=null && Feeds.States.Any(x=>
                p.Text.StartsWith(x+"   ",StringComparison.Ordinal) && SafeLabel(p.Text.Substring(x.Length+3),p.Provider));
        }
        internal static void Validate(AutoLink link)
        {
            if(link.Tasks==null || link.Tasks.Length>Limit)throw new FormatException();
            if(link.Tasks.Length==0)return;
            if(!ShareProtection.Valid(link.Secret))throw new FormatException("タスクの自動共有には暗号化が必要です。");
            var seen=new HashSet<string>();
            foreach(var task in link.Tasks)
            {
                if(task==null || !Feeds.Sources.Contains(task.Provider) || !link.Providers.Contains(task.Provider) || !SafeId(task.LocalId) ||
                   !SafeLabel(task.Label,task.Provider) || !seen.Add(task.Key))throw new FormatException("共有するタスクを再選択してください。");
            }
        }
        internal static void Append(Snapshot snap,AutoLink link,List<PromptItem> result)
        {
            Validate(link);
            foreach(var task in link.Tasks)
            {
                var r=snap.Rows.FirstOrDefault(x=>x.Key==task.Key);
                if(!Eligible(snap,r))continue;
                string state=Feeds.States.Contains(r.State)?r.State:"不明";
                var item=new PromptItem{Provider=task.Provider,Utc=r.Utc,Kind="task",Text=state+"   "+task.Label};
                if(!IsSummary(item) || Sharing.Check(item)!="")throw new FormatException();
                result.Add(item);
            }
        }
    }

    internal sealed class ShareTaskPicker:ShareForm
    {
        readonly DataGridView grid;
        readonly TextBox search,label;
        readonly Label total;
        readonly Button remove;
        readonly List<Row> choices;
        readonly Dictionary<string,ShareTask> picked=new Dictionary<string,ShareTask>();
        internal ShareTask[] Result;
        internal ShareTaskPicker(Snapshot data,string[] providers,ShareTask[] previous):base("共有するタスクを選択",816,556)
        {
            L("共有するタスクを選択",20,10,456,36,Heading);
            L("選んだ親会話の表示名を固定し、状態・記録日時を更新します。本文や今後のタイトルは追従しません。",20,52,775,27);
            L("絞り込み",20,89,88,27,Strong);
            search=Add(new TextBox{MaxLength=128},106,89,486,29,"対象タスクのタイトルを検索");
            total=L("",606,89,187,26,Strong);
            grid=Table("許可するタスク",20,127,774,218,new[]{"選択","AI","状態","会話名（端末内）"},new[]{82,119,96,0});
            L("共有する表示名",20,358,145,26,Strong);
            label=Add(new TextBox{MaxLength=160},162,358,632,29,"相手に見せる固定表示名");
            L("会話名に指示文などが入っていることがあります。必要なら別名に書き換えてから1件ずつ追加してください。",20,391,775,28);
            B("表示名を確定して追加・更新",20,430,242,Pick,true);
            remove=B("選択を外す",275,430,124,RemoveItem);
            B("すべて外す",410,430,116,delegate{picked.Clear();Fill();});
            B("キャンセル",501,497,130,Close);
            B("選択を反映",644,497,150,delegate{Result=picked.Values.ToArray();DialogResult=DialogResult.OK;},true);
            choices=data.Rows.Where(x=>ShareTask.Eligible(data,x) && providers.Contains(x.Provider)).OrderByDescending(x=>x.Utc).ToList();
            foreach(var old in previous.Where(v=>choices.Any(x=>x.Key==v.Key)))picked[old.Key]=old;
            grid.CurrentCellChanged+=delegate{Preview();};
            search.TextChanged+=delegate{Fill();};
            Fill();
        }
        Row Current {get{return grid.CurrentRow==null?null:grid.CurrentRow.Tag as Row;}}
        void Fill()
        {
            grid.Rows.Clear();
            var q=search.Text.Trim();
            foreach(var r in choices.Where(r=>String.IsNullOrEmpty(q) || (r.Provider+" "+r.Title).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0)
                .OrderByDescending(r=>picked.ContainsKey(r.Key)).Take(500))
            {
                int i=grid.Rows.Add(picked.ContainsKey(r.Key)?"選択済み":"—",r.Provider,r.State,Summary(r.Title));grid.Rows[i].Tag=r;
            }
            total.Text="選択 "+picked.Count+" / "+ShareTask.Limit+" 件";
            Preview();
        }
        void Preview()
        {
            var row=Current;remove.Enabled=row!=null && picked.ContainsKey(row.Key);
            label.Text=row==null?"":remove.Enabled?picked[row.Key].Label:Feeds.Clean(row.Title,160);
        }
        void Pick()
        {
            var row=Current;if(row==null)return;
            if(picked.Count>=ShareTask.Limit && !picked.ContainsKey(row.Key)){Warn("共有するタスクは24件までです。");return;}
            var name=Feeds.Clean(label.Text,160);
            if(!ShareTask.SafeLabel(name,row.Provider)){Warn("個人情報や秘密情報を含まない表示名を入力してください。");return;}
            if(picked.Values.Any(p=>p.Key!=row.Key && p.Provider==row.Provider && p.Label==name))
            {Warn("同じ AI で選択したほかのタスクと区別できる表示名にしてください。");return;}
            picked[row.Key]=new ShareTask{Provider=row.Provider,LocalId=row.Id,Label=name};
            Fill();
        }
        void RemoveItem(){var r=Current;if(r!=null)picked.Remove(r.Key);Fill();}
    }
}
