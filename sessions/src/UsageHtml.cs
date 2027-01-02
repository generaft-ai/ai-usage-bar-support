using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace UsageSessions
{
    // Only known service and plan labels are allowed in this offline aggregate.
    internal static class UsageHtml
    {
        static readonly CultureInfo Iso=CultureInfo.InvariantCulture;
        static string Number(long n){return n>0?n.ToString("N0",Iso):"—";}
        static string Label(string provider){
            switch(provider){
                case "Codex":case "Claude Code":case "Grok":case "Kimi":
                case "Antigravity":case "Sakana":case "Muse":case WorkAi.Copilot:case WorkAi.Gemini:return provider;
                default:return "その他";
            }
        }
        static string Width(long count,long total){
            return (total>0?Math.Min(100m,Math.Max(0m,100m*count/total)):0m).ToString("0.###",Iso)+"%";
        }
        static string Share(long count,long total){
            if(count<=0 || total<=0)return "—";
            decimal p=Math.Min(100m,100m*count/total);
            if(p<0.1m)return "&lt;0.1%";
            if(p>99.9m && p<100m)return "&gt;99.9%";
            return p.ToString("0.0",Iso)+"%";
        }
        static void Metric(StringBuilder b,string title,long value,string unit,string hint){
            b.Append("<div><dt>").Append(title).Append("</dt><dd");
            if(value>999999999)b.Append(" class='long'");
            b.Append(">").Append(Number(value));
            if(value>0)b.Append("<small>").Append(unit).Append("</small>");
            b.Append("</dd><dd class='hint'>").Append(hint).Append("</dd></div>");
        }
        static void Header(StringBuilder b,UsageReport r){
            b.Append("<header><div class='brand'><span class='logo' aria-hidden='true'><i></i><i></i><i></i></span>AI Usage Bar <span>Sessions</span></div>");
            b.Append("<div class='issued'>作成　").Append(r.AsOf.ToString("yyyy/MM/dd HH:mm",Iso)).Append("</div></header>");
            if(r.Sample)b.Append("<div class='demo'>サンプル　／　すべて架空データです</div>");
        }
        const string Signature="<div class='foot'><span>AI Usage Bar Sessions　/　1.4.29</span><span>氏名・メールアドレス・会話名・本文は含みません</span></div>";
        static string Money(decimal? value,int digits){
            if(!value.HasValue || value<0 || decimal.Round(value.Value,digits)!=value.Value)return "—";
            if(digits==0)return "¥"+value.Value.ToString("N0",Iso);
            return "$"+value.Value.ToString("#,0.00####",Iso);
        }
        static void DetailTable(StringBuilder b,UsageReport r,bool shared){
            var lines=r.Lines.Where(x=>x!=null && x.Shared==shared).ToList();
            if(lines.Count==0)return;
            string scope=shared?"許諾された共有分":"自分";
            b.Append("<div class='sheet' role='region' tabindex='0' aria-label='").Append(scope).Append("の明細'>")
                .Append("<table class='ledger'><colgroup><col><col><col><col><col><col></colgroup><thead><tr><th class='scope").Append(shared?" team":"")
                .Append("' colspan='6'>").Append(scope).Append("</th></tr>")
                .Append("<tr><th scope='col'>AI</th><th scope='col'>会話・作業</th><th scope='col'>契約プラン</th>")
                .Append("<th scope='col'>支払済み<br>JPY</th><th scope='col'>支払済み<br>USD</th>")
                .Append("<th scope='col'>追加利用<br>USD・参考</th></tr></thead><tbody>");
            foreach(var line in lines){
                string plans=UsageLine.SafePlans(line.Plans??"");
                b.Append("<tr><th scope='row'>").Append(WebUtility.HtmlEncode(Label(line.Name))).Append("</th><td>")
                    .Append(line.Count>=0?line.Count.Value.ToString("N0",Iso)+" 件":"—").Append("</td><td>")
                    .Append(String.IsNullOrWhiteSpace(plans)?"—":WebUtility.HtmlEncode(plans)).Append("</td><td>")
                    .Append(Money(line.Jpy,0)).Append("</td><td>").Append(Money(line.Usd,2)).Append("</td><td>")
                    .Append(Money(line.Meter,6)).Append("</td></tr>");
            }
            b.Append("</tbody></table></div>");
        }
        static void Details(StringBuilder b,UsageReport r,string period){
            if(!r.Lines.Any(x=>x!=null && (r.Team || !x.Shared)))return;
            b.Append("<section class='details'>");
            Header(b,r);
            b.Append("<div class='title'><h2><em>03</em>AI 別の契約と支払い</h2><strong>").Append(period).Append("</strong></div>");
            b.Append("<p class='hint'>会話・作業は最終更新月、支払額は領収書の支払月で集計しています。")
                .Append("「—」は未確認または共有対象外です。</p>");
            if(r.InProgress || r.Partial)b.Append("<p class='warning'>")
                .Append(r.InProgress?"月の途中の集計です。":"").Append(r.Partial?"一部の記録を集計できませんでした。":"").Append("</p>");
            DetailTable(b,r,false);
            if(r.Team)DetailTable(b,r,true);
            if(r.Team && r.HasShared)b.Append("<aside><strong>配布の前に</strong><p>共有分は、各メンバーが許諾した項目だけを集計しています。少人数の場合、プランや金額から個人を推測できることがあります。共有先を確認してください。</p></aside>");
            b.Append("<footer><h2>契約と支払額の読み方</h2>")
                .Append("<p>契約プランは、端末の記録・公式ツール・請求画面・領収書で確認できた名称です。複数の名称は「 / 」で区切ります。</p>")
                .Append("<p>支払済みは確認できた領収書の合計です。円と米ドルは別々に集計し、金額が 0 と確認できた場合だけ 0 と表示します。</p>")
                .Append("<p>追加利用はサービス側が計測した参考額です。領収書と重なる場合があるため、支払額に加算しません。</p>")
                .Append(Signature).Append("</footer></section>");
        }
        internal static string Render(UsageReport r){
            var b=new StringBuilder(14000);
            var focus=r.Current;
            var month=r.Month;
            var prev=r.Trend.FirstOrDefault(m=>m.Month==month.AddMonths(-1));
            long last=prev==null?0:prev.Count;
            long top=r.Trend.Select(m=>m.Count).DefaultIfEmpty(0L).Max();
            string period=month.ToString("yyyy年 M月",Iso);
            string comparison="前月差　比較できる記録なし";
            if(focus.Count>0 && last>0){
                long change=focus.Count-last;
                comparison="前月差　"+(change>0?"+":"")+change.ToString("N0",Iso)+" 件";
                if(r.InProgress || r.Partial)comparison+="（参考）";
            }

            b.Append(@"<!doctype html>
<html lang='ja'><head><meta charset='utf-8'>
<meta http-equiv='Content-Security-Policy' content=""default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; object-src 'none'"">
<meta name='viewport' content='width=device-width, initial-scale=1'><meta name='referrer' content='no-referrer'>
<title>").Append(r.Sample?"【架空データ】":"").Append("AI 活用レポート　").Append(period)
                .Append("</title><style>").Append(Style).Append("</style></head><body>").Append(focus.Slices.Count>=8?"<main class='many'>":"<main>");
            Header(b,r);
            b.Append("<div class='title'><h1>AI 活用レポート</h1><strong>").Append(period).Append("</strong></div>");
            b.Append("<div class='badges'><span>").Append(r.Team?"チーム集計　／　自分と許可された共有分":"個人集計　／　この PC").Append("</span>");
            if(r.InProgress)b.Append("<span class='warn'>月の途中の集計</span>");
            if(r.Team && !r.HasShared)b.Append("<span class='warn'>自分以外の共有記録は確認できません</span>");
            if(r.Partial)b.Append("<span class='warn'>一部の記録を集計できませんでした</span>");
            b.Append("</div>");
            b.Append("<dl>");
            Metric(b,"会話・作業の記録",focus.Count,"件",comparison);
            Metric(b,"記録のある AI",focus.Tools,"種類","「その他」はまとめて表示");
            if(r.Team)Metric(b,"記録のある集計元",focus.People,"件","同じ人が重複する場合あり");
            else Metric(b,"前月の記録数",last,"件",month.AddMonths(-1).ToString("yyyy年 M月",Iso));
            b.Append("</dl>");
            b.Append("<section><div class='head'><h2><em>01</em>記録数の推移</h2><span>最終更新月ごと　／　単位は件</span></div>");
            b.Append("<ol aria-label='6 か月の記録数'>");
            foreach(var m in r.Trend){
                bool selected=m.Month==month;
                b.Append(selected?"<li class='selected'>":"<li>");
                b.Append("<span class='month'>").Append(m.Month.ToString("yyyy年 M月",Iso)).Append("</span>");
                b.Append("<div class='plot'><b>").Append(Number(m.Count)).Append("</b>");
                if(m.Count>0)b.Append("<i aria-hidden='true' style='height:").Append(Width(m.Count,top)).Append("'></i>");
                b.Append("</div></li>");
            }
            b.Append("</ol></section>");
            b.Append("<section><div class='head'><h2><em>02</em>AI 別の内訳</h2><span>").Append(period).Append("　／　記録数の多い順</span></div>");
            if(focus.Count<=0 || r.Providers.Count==0){
                b.Append("<div class='empty'><strong>この月の会話・作業の記録は確認できませんでした</strong><br>対象月や接続先");
                if(r.Team)b.Append("、共有の範囲");
                b.Append("を確かめてください。利用がなかったとは限りません。</div>");
            }else{
                b.Append("<table aria-label='AI 別の記録数と構成比'><thead><tr><th scope='col'>AI</th><th scope='col'>記録数</th><th scope='col'>全体に占める割合</th><th scope='col'>")
                    .Append(r.Team?"集計元":"更新日数").Append("</th></tr></thead><tbody>");
                foreach(var item in r.Providers){
                    if(item.Count<=0)continue;
                    int extra=r.Team?item.People:item.Days;
                    b.Append("<tr><th scope='row'>").Append(Label(item.Name)).Append("</th><td>")
                        .Append(Number(item.Count)).Append(" 件</td><td><div class='share'><div aria-hidden='true'><i style='width:")
                        .Append(Width(item.Count,focus.Count)).Append("'></i></div><b>").Append(Share(item.Count,focus.Count))
                        .Append("</b></div></td><td>").Append(Number(extra)).Append(extra<=0?"":r.Team?" 件":" 日").Append("</td></tr>");
                }
                b.Append("</tbody></table>");
            }
            b.Append("</section><aside><strong>次の相談で</strong><p>");
            if(focus.Count<=0)b.Append("まず、どの AI の記録を確認できるか一緒に確かめましょう。");
            else if(r.Team)b.Append("繰り返し使っている仕事は何ですか。チームで共有できる手順を一つ選びましょう。");
            else b.Append("どの仕事で AI が役に立ちましたか。次に試したい作業を一つ選びましょう。");
            b.Append("</p></aside><footer><h2>数字の読み方</h2>");
            if(r.SakanaApiCount>0)
                b.Append("<p><strong>").Append(r.SakanaNote).Append("</strong> この PC からの直接送信分を含みます。外部 API の全履歴は対象外です。Muse はメイン会話のみです。</p>");
            else if(r.SakanaUnknown)
                b.Append("<p>この PC の Muse はメイン会話のみ。Sakana の会話数は未確認です。残量連携のみでは取得できません。</p>");
            else if(!r.Sample && r.Trend.Any(m=>m.Slices.Any(x=>x.Name=="Muse" || x.Name=="Sakana")))
                b.Append("<p>この PC の Muse はメイン会話のみ、Sakana は確認できた記録のみです。API 呼び出し回数は含みません。</p>");
            b.Append("<p>最終更新月で集計。子タスクを除き、手入力・取り込み・依頼記録を含みます。送信回数や生産性は示しません。</p>");
            b.Append(r.Team?"<p>集計元は自分と共有元を含み、利用人数とは異なります。月によって集計範囲が変わります。Gmail 経由の共有は当月分のみです。</p>":
                "<p>更新日数は、各 AI の記録の最終更新日を重複なく数えた日数です。実際に使った日数と異なることがあります。</p>");
            b.Append("<p>「—」は記録なし、または未確認です。割合は四捨五入しています。再開した会話や作業は集計月が変わります。</p>");
            b.Append(Signature).Append("</footer>");
            Details(b,r,period);
            return b.Append("</main></body></html>").ToString();
        }

        const string Style=@"
*{box-sizing:border-box}
body{margin:0;background:#eef1f8;color:#192541;font:14px/1.55 'Yu Gothic UI','Meiryo',sans-serif;font-variant-numeric:tabular-nums}
main{width:min(100%,850px);padding:35px 45px;margin:28px auto;background:white;box-shadow:0 5px 40px #25375a12}
header,.title,.head,.foot,.brand,.badges,.share,aside{display:flex;align-items:center}
header,.title,.head,.foot{justify-content:space-between}
header{padding:0 0 14px;border-bottom:1px solid #d4dce9}
.brand{font:700 15px 'Segoe UI',sans-serif;letter-spacing:.2px;color:#232e52}
.brand span:last-child{font-weight:500;color:#5a6490;margin-left:6px}
.logo{height:22px;display:inline-flex;align-items:flex-end;gap:3px;margin-right:10px}
.logo i{border-left:5px solid #5146d9;height:10px}
.logo i:nth-child(2){height:19px}.logo i:last-child{height:15px;border-color:#00837c}
.issued,.head span,.foot,.hint,dt,thead th,footer p{color:#4b5973}
.issued,.head span,.foot,.hint,thead th,footer p{font-size:12px}
.demo{margin-top:12px;padding:5px;text-align:center;border:1px dashed #87601e;color:#785016;background:#fffae7;font-weight:700;letter-spacing:1px}
.title{margin:15px 0 7px}.title strong{font-size:23px;letter-spacing:.3px;color:#4239b9}
h1,h2,p,ol,dl,dd{margin:0}h1{font-size:29px;letter-spacing:.04em;line-height:1.4}
.badges{gap:8px;flex-wrap:wrap}.badges span{font-size:12px;font-weight:600;padding:3px 10px;color:#12635f;background:#eaf9f6;border-radius:5px}
.badges .warn{color:#834a13;background:#fff3de}
dl{display:grid;grid-template-columns:1.13fr 1fr 1fr;margin:17px 0 0;border:1px solid #d7dfee;border-radius:10px;border-top:3px solid #5146d9;background:#f8f9fe}
dl>div{margin:12px 0;padding:0 17px;min-width:0}
dl>div+div{border-left:1px solid #d7dfee}dt{font-size:13px;font-weight:600}
dd:not(.hint){font:700 30px/1.3 'Segoe UI','Yu Gothic UI',sans-serif;margin:2px 0 3px}
dd.long:not(.hint){font-size:18px;overflow-wrap:anywhere}small{font-size:13px;margin-left:6px}
dl>div:first-child dd:not(.hint){color:#443ac1}
section,aside,footer{margin-top:22px}.head{margin:0 0 9px}
h2{font-size:17px}em{color:#5146d9;font:700 13px 'Segoe UI',sans-serif;letter-spacing:.8px;margin-right:10px}
ol{list-style:none;display:grid;grid-template-columns:repeat(6,minmax(0,1fr));padding:0}
li{display:flex;flex-direction:column-reverse;text-align:center}
.plot{display:flex;flex-direction:column;align-items:center;justify-content:flex-end;position:relative;height:134px;padding:26px 3px 0;border-bottom:1px solid #aebcd3}
.plot i{border-left:38px solid #8594bf;min-height:2px;flex:none}
.plot b{font-size:14px;margin-bottom:3px;line-height:19px;overflow-wrap:anywhere;max-width:100%;flex:none}
.month{padding-top:6px;font-size:12px;color:#52617c}
.selected .month,.selected .plot b{color:#443ac1;font-weight:700}.selected i{border-color:#5146d9}
table{border-collapse:collapse;width:100%;table-layout:fixed;text-align:right}
th,td{padding:6px 10px;border-bottom:1px solid #dee4ef;overflow-wrap:anywhere}
thead{background:#f0f3fa}thead th{border-top:1px solid #dee4ef}
th:first-child{text-align:left;width:23%}th:nth-child(2){width:21%}th:last-child{width:18%}
thead th:nth-child(3){text-align:left}
.share{gap:10px}.share div{flex:1;background:#e8f1f3}
.share i{display:block;min-width:2px;border-top:8px solid #00837c}.share b{width:59px;font-size:13px}
aside{padding:12px 15px;gap:17px;border-left:4px solid #00837c;background:#eff9f7;font-size:13px}
aside strong{color:#006861;white-space:nowrap}
.empty{text-align:center;padding:24px 10px;background:#f6f8fd;border:1px dashed #aab6cc;line-height:2}
footer h2{font-size:13px;margin-bottom:4px}footer p{margin:2px 0}
.foot{border-top:1px solid #d7dfee;margin-top:12px;padding-top:9px}
.details{margin-top:34px;padding-top:28px;border-top:2px solid #d7dfee}
.details .title h2{font-size:22px}.warning{margin-top:4px;font-size:13px;color:#834a13}
.sheet{margin-top:20px}.ledger col{width:15%}.ledger col:first-child{width:18%}
.ledger col:nth-child(2){width:13%}.ledger col:nth-child(3){width:24%}
.ledger .scope{background:white;color:#443ac1;border-top:0;border-left:4px solid #5146d9;font-size:15px}
.ledger .scope.team{color:#006861;border-color:#00837c;border-bottom-color:#dee4ef}
.ledger td:nth-child(3){text-align:left}.ledger td:nth-child(4),.ledger td:nth-child(5){font-weight:600}
.ledger td:last-child{color:#4b5973;background:#f8f9fe}
@media screen and (max-width:660px){
main{margin:0;padding:18px 14px}body{font-size:13px}
.issued{font-size:10px}.brand{font-size:12px}.title strong{font-size:17px}h1{font-size:21px}
.head,.foot,aside{align-items:flex-start;flex-direction:column;gap:4px}
dl{grid-template-columns:1fr}dl>div{margin:0;padding:9px 13px;display:grid;align-items:center;grid-template-columns:1fr 1fr;gap:3px}
dl>div+div{border:0;border-top:1px solid #d7dfee}dd:not(.hint){font-size:23px;text-align:right}.hint{grid-column:span 2}
.plot i{border-width:22px}.plot b,.month{font-size:11px}.plot{height:130px;padding-top:37px}
th,td{padding:7px 3px}th:first-child{width:27%}th:nth-child(2){width:22%}th:last-child{width:19%}
.share{gap:3px}.share b{width:44px;font-size:11px}
.details .title{align-items:flex-start;flex-direction:column}.details .title h2{font-size:19px}
.sheet{overflow-x:auto}.ledger{min-width:620px}.ledger th:first-child{position:sticky;left:0}
.ledger tbody th{background:white}.ledger thead th:first-child:not(.scope){background:#f0f3fa}}
@page{size:A4 portrait;margin:12mm 13mm}
@media print{
html,body{background:white;margin:0;font-size:13px;-webkit-print-color-adjust:exact;print-color-adjust:exact}
main{padding:0;margin:0;width:100%;box-shadow:none}
header{padding-bottom:10px}.demo{margin-top:10px}.title{margin-top:12px}
section,aside,footer{margin-top:16px}dl{margin-top:14px}dl>div{margin:10px 0}
.plot{height:115px}th,td{padding:5px 9px}
.many>section:not(.details),.many>aside,.many>footer,.many>dl{margin-top:10px}
.many .plot{height:96px}.many>section:not(.details) :is(th,td){padding:3px 9px}
.many>aside{padding-top:8px;padding-bottom:8px}
.demo~section,.demo~aside,.demo~footer{margin-top:13px}.demo~section .plot{height:104px}
section,dl,aside,footer,tr{break-inside:avoid}
.details{padding:0;border:0;break-before:page;break-inside:auto}
.details .title,thead{break-after:avoid}.sheet{margin-top:16px}.ledger th,.ledger td{padding:5px 7px}
}";
    }
}
