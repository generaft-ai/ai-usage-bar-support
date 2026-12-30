using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    // This projection is transient. Neither an access key nor a shared message
    // belongs in a main-window control, tooltip, cache, or diagnostic.
    internal sealed class MemberCell
    {
        internal string Provider="",Plan="—",Paid="—",Info="";
        internal int? Conversations;
        internal int Running;
        internal bool RunningKnown,Alert;
        internal DateTime Updated;
        internal List<Quota> Quotas=new List<Quota>();
    }

    internal sealed class MemberUsage
    {
        internal string Name="",Status="記録待ち";
        internal bool Encrypted,Alert;
        internal DateTime Updated;
        internal List<MemberCell> Cells=new List<MemberCell>();

        internal static List<MemberUsage> Load(DateTime now)
        {
            var members=new List<MemberUsage>();
            foreach(var peer in Sharing.Load())
            {
                int errors;
                var input=Sharing.ReadPeer(peer,out errors);
                members.Add(Build(peer,input,errors,now));
            }
            try{
                foreach(var v in MailRelay.Local.Inbox()){
                    var m=Build(v.Peer,v.Items,v.Errors,now,fromMail:true);
                    if(m.Cells.Count==0)m.Status=v.Status;
                    members.Add(m);
                }
            }catch{members.Add(new MemberUsage{Name="メール連携",Alert=true,Status="要確認"});}
            return members;
        }

        // Writers emit the same prefix. Only single exports include the
        // parenthesized source note. Never copy this note to the dashboard.
        static readonly Regex Limit=new Regex(
            @"\A([^\r\n\t]{1,80})   残り ((?:0|[1-9][0-9]?|100)(?:[.,][0-9])?)%(?:（[^\r\n]*）)?\z",
            RegexOptions.CultureInvariant);
        static readonly Regex Label=new Regex(
            @"\A(?:[0-9]{1,3}(?:時間|日)|日間|週間|月間|契約枠|枠 [1-8]|(?:Claude/GPT|Gemini) (?:5時間|日間|週間|月間)|(?:Opus|Sonnet|Haiku|Fable|Focus|Mythos)(?: [0-9]+(?:\.[0-9]+)?)?)\z",
            RegexOptions.CultureInvariant);
        static Quota ParseQuota(PromptItem item,Dictionary<string,string> other)
        {
            var match=Limit.Match(item.Text);
            if(!match.Success)return null;
            string label=match.Groups[1].Value;
            bool live=item.SharedUtc!=DateTime.MinValue;
            if(label.Trim()!=label || label.Contains("  ") || (live && !item.Text.EndsWith("%",StringComparison.Ordinal)))
                return null;
            double left;
            if(!Double.TryParse(match.Groups[2].Value.Replace(',','.'),NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out left) || left>100)return null;
            if(!Label.IsMatch(label) && !(item.Provider=="Claude Code" && ClaudeQuotaLabel.Extra(label)))
            {
                // Custom single-export labels may be private. Group them within
                // this provider only and discard the temporary mapping.
                if(live || !item.Text.EndsWith("）",StringComparison.Ordinal))return null;
                if(!other.ContainsKey(label))other.Add(label,"個別枠 "+(other.Count+1));
                label=other[label];
            }
            return new Quota{Provider=item.Provider,Label=label,Utc=item.Utc,Remaining=left,
                Detail=live?"自動共有":"単発共有"};
        }
        static bool ValidTime(DateTime value,DateTime now)
        {
            return value.Kind==DateTimeKind.Utc && value.Year>=1970 && value<=now;
        }
        static bool Live(PromptItem item){return item.SharedUtc!=DateTime.MinValue;}

        internal static MemberUsage Build(Peer peer,List<PromptItem> input,int errors,DateTime now,bool fromMail=false)
        {
            var result=new MemberUsage{Name=peer==null?"":peer.Name??"",Encrypted=peer!=null && !String.IsNullOrEmpty(peer.Secret)};
            if(peer==null || !peer.Enabled){result.Status="受け取り停止";return result;}
            if(String.IsNullOrWhiteSpace(peer.Folder)){result.Status="受取先未設定";return result;}
            var source=new List<PromptItem>();
            string month=Activity.Period(now.ToLocalTime());
            // Keep the envelope's two-minute clock tolerance for mail only.
            // The reporting month and freshness still use the viewer's actual time.
            var upper=fromMail?now.AddMinutes(2):now;
            foreach(var item in input??new List<PromptItem>())
            {
                if(item==null || (item.Kind!="quota" && item.Kind!="task" && item.Kind!="account" &&
                    item.Kind!="activity" && item.Kind!="billing"))continue;
                if(!ValidTime(item.Utc,upper) || (Live(item) && !ValidTime(item.SharedUtc,upper)) ||
                    Sharing.Check(item)!=""){errors++;continue;}
                if(Live(item) && item.SharedUtc<now.AddDays(-1))continue;
                if(item.Kind=="task")
                {
                    string state=Feeds.States.FirstOrDefault(s=>item.Text.StartsWith(s+"   ",StringComparison.Ordinal));
                    if(state==null || (Live(item) && (!result.Encrypted || !ShareTask.IsSummary(item)))){errors++;continue;}
                    source.Add(new PromptItem{Provider=item.Provider,Utc=item.Utc,SharedUtc=item.SharedUtc,Kind="task",Text=state+"   —"});
                }
                else if(item.Kind=="quota" || PromptCenter.TargetMonth(item)==month)source.Add(item);
            }
            bool automatic=false,manual=false;
            foreach(var group in source.GroupBy(x=>x.Provider).OrderBy(g=>g.Key))
            {
                var filtered=group.Where(i=>i.Kind!="quota").ToList();
                var aliases=new Dictionary<string,string>(StringComparer.Ordinal);
                var limits=new List<KeyValuePair<Quota,PromptItem>>();
                var cell=new MemberCell{Provider=group.Key};
                foreach(var item in group.Where(p=>p.Kind=="quota"))
                {
                    var q=ParseQuota(item,aliases);
                    if(q==null){cell.Alert=true;errors++;continue;}
                    limits.Add(new KeyValuePair<Quota,PromptItem>(q,item));
                }
                foreach(var batch in limits.GroupBy(pair=>pair.Key.Label))
                {
                    // Use observation time, never the copy/sync time. Conflicting
                    // latest samples suppress this label, even if an older one exists.
                    var latest=batch.OrderByDescending(pair=>pair.Key.Utc).ThenByDescending(pair=>pair.Value.SharedUtc).First();
                    var q=latest.Key;
                    if(batch.Any(pair=>pair.Key.Utc==q.Utc && pair.Key.Remaining!=q.Remaining))
                    {
                        cell.Alert=true;errors++;continue;
                    }
                    cell.Quotas.Add(q);
                    if(q.Utc<now.AddMinutes(-30))cell.Alert=true;
                    filtered.Add(new PromptItem{Provider=q.Provider,Kind="quota",Text=q.Label+"   残り "+q.Percent,
                        Utc=q.Utc,SharedUtc=latest.Value.SharedUtc});
                }
                if(filtered.Count==0)continue;
                var line=TeamBoard.Build(peer,filtered,0,now).Single();
                cell.Plan=Regex.IsMatch(line.Plan,@"\A[\p{L}\p{N} .+()_（）-]{1,48}\z")?line.Plan:"—";
                cell.Paid=line.Paid;
                cell.Conversations=line.Conversations;
                cell.Running=line.RunningRecords;
                cell.RunningKnown=filtered.Any(i=>i.Kind=="task" && Live(i) && i.SharedUtc>=now.AddMinutes(-30));
                cell.Updated=line.Updated;
                cell.Alert|=line.Alert || cell.Updated<now.AddMinutes(-30);
                cell.Info="今月の会話 "+(cell.Conversations.HasValue?cell.Conversations.Value.ToString("N0")+" 件":"—")+
                    "　作業中 "+(cell.RunningKnown?cell.Running+" 件":"—")+"\r\nプラン "+cell.Plan+"　支払済み "+cell.Paid;
                if(cell.Quotas.Any(q=>q.Utc<now.AddMinutes(-30)))cell.Info+="\r\n30分を過ぎた残量は過去の記録です。";
                if(line.Alert || errors!=0)cell.Info+="\r\n共有状況や記録の詳細を確認してください。";
                automatic|=filtered.Any(Live);
                manual|=filtered.Any(i=>!Live(i));
                if(cell.Updated>result.Updated)result.Updated=cell.Updated;
                result.Cells.Add(cell);
            }
            bool stale=result.Cells.Count>0 && result.Updated<now.AddMinutes(-30);
            result.Alert=errors!=0 || result.Cells.Any(c=>c.Alert);
            result.Status=errors!=0?"要確認":stale?"更新待ち":automatic?(manual?"自動＋単発":"自動共有"):manual?"単発共有":"記録待ち";
            return result;
        }
    }
}
