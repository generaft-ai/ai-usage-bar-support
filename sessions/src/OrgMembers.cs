using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions
{
    internal sealed class OrgMembers : ShareForm
    {
        readonly DataGridView grid;
        readonly TextBox query;
        readonly ComboBox filter;
        readonly Label summary;
        readonly Timer timer=new Timer{Interval=300};
        readonly bool demo,ms;
        OrgView snapshot;
        OrgMember[] rows=new OrgMember[0];
        bool dirty;
        internal OrgMembers(bool microsoft,OrgView view,bool example):base("メンバーの利用状況",822,522){
            snapshot=view;demo=example;ms=microsoft;
            SuspendLayout();
            L((example?"見本　／　":"")+(ms?"Microsoft 365 Copilot":"Google Workspace • Gemini"),21,11,776,40,Heading);
            L(ms?"対象はライセンス保有者です。最終利用日には直近 28 日より前の日付も含まれます。":
                "停止中のアカウントも含みます。直近 28 日分の利用イベントは質問数と異なります。",22,53,777,31);
            L("検索",22,93,54,31,Strong);
            query=Add(new TextBox{MaxLength=200},82,94,314,32,"アカウントを検索");
            filter=Combo("利用状況で絞り込む",412,94,189);
            filter.Items.AddRange(new[]{"すべて","利用あり","利用記録なし","未確認"});filter.SelectedIndex=0;
            summary=L("",609,90,192,36,Strong);
            grid=Table("直近 28 日のメンバー別利用状況",22,138,776,280,
                new[]{"アカウント","利用状況",ms?"プロンプト":"利用イベント","最終利用日（UTC）"},new[]{0,128,130,168});
            grid.VirtualMode=true;
            grid.CellValueNeeded+=(s,e)=>{
                if(e.RowIndex<0 || e.RowIndex>=rows.Length)return;
                var r=rows[e.RowIndex];
                e.Value=e.ColumnIndex==0?r.Name:e.ColumnIndex==1?r.Active==null?"未確認":r.Active.Value?"利用あり":"記録なし":
                    e.ColumnIndex==2?r.Count.HasValue?r.Count.Value.ToString("N0"):"—":r.Latest.HasValue?r.Latest.Value.ToString("yyyy/MM/dd"):"—";
            };
            L("「記録なし」は対象期間のレポート内の状態です。未反映の場合があります。\n明細はこの画面だけで確認できます。社内で許可された範囲でお使いください。",22,439,622,59);
            B("閉じる",658,450,139,Close);
            query.TextChanged+=delegate{dirty=true;};
            filter.SelectedIndexChanged+=delegate{DrawRows();};
            timer.Tick+=delegate{
                if(!demo){
                    var current=OrgSync.For(ms).Current;
                    if(current.Report==null){Close();return;}
                    if(current.Report!=snapshot.Report){snapshot=current;dirty=true;}
                    if(current.Message!="" && !current.Busy){Close();return;}
                }
                if(dirty)DrawRows();
            };
            Shown+=delegate{DrawRows();timer.Start();};
            ResumeLayout(true);
        }
        void DrawRows(){
            dirty=false;
            var text=query.Text.Trim();int k=filter.SelectedIndex;
            var list=snapshot.Report.Members;
            rows=list.Where(r=>(k==0 || (k==1?r.Active==true:k==2?r.Active==false:!r.Active.HasValue)) &&
                    (text=="" || r.Name.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
            grid.RowCount=rows.Length;
            grid.Invalidate();
            summary.Text=rows.Length.ToString("N0")+" / "+list.Count.ToString("N0")+" 件";
        }
        protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    }
}
