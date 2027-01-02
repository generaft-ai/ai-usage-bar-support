using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Text;
using System.Xml;
using System.Text.RegularExpressions;

namespace UsageSessions
{
    // Export only local amounts. Never export peer data, email metadata, inputs, file paths or IDs.
    internal static class FinanceExport
    {
        const string Main="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string Rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        internal static List<object[]> Records(string month,List<Bill> bills,ReceiptCache cache,DollarRate rate)
        {
            var rows=new List<object[]>{new object[]{"対象月","区分","支払日","AI","プラン","通貨","支払済み","登録固定費","登録従量分","従量区分","支払参考円","USD 参考レート","基準日","レート出典","領収書の取得時刻（端末時刻）"}};
            foreach(var p in cache.Items.Where(a=>Activity.Period(a.Day)==month).OrderBy(a=>a.Day).ThenBy(a=>a.Provider)){
                bool use=p.Currency=="USD" && rate!=null;
                rows.Add(new object[]{month,"領収書",Renewal.Format(p.Day),p.Provider,p.Plan,p.Currency,p.Amount,null,null,null,
                    use?Decimal.Round(p.Amount*rate.Value,0,MidpointRounding.AwayFromZero):(decimal?)null,
                    use?(decimal?)rate.Value:null,use?rate.Day:null,use?rate.Source:null,cache.Updated.ToLocalTime().ToString("yyyy-MM-dd HH:mm",Activity.Iso)});
            }
            foreach(var b in bills.Where(v=>v.Month==month && (v.Fee.HasValue || v.Usage.HasValue)).OrderBy(v=>v.Provider)){
                rows.Add(new object[]{month,"本人登録",null,b.Provider,b.Plan,b.Currency,null,b.Fee,b.Usage,
                    !b.Usage.HasValue?null:b.Estimate?"概算":"申告",null,null,null,null,null});
            }
            return rows;
        }
        internal static List<object[]> Comparison(DateTime target,List<SpendLine> lines)
        {
            var rows=new List<object[]>{new object[]{"対象月","AI","プラン","プランの取得元","支払済 JPY","支払済 USD","前月 JPY","前月 USD",
                "会話数","完了数","更新日数","更新日単価 JPY","更新日単価 USD","予測対象月","予測 JPY","予測 USD","予測の根拠","更新日","更新日の根拠","解約期限","見直し候補"}};
            foreach(var x in lines.Where(a=>a.Entry.Mine)){
                var activity=x.Entry.Activity;
                rows.Add(new object[]{Activity.Period(target),x.Entry.Provider,x.Plan,x.PlanSource,x.Yen,x.Dollar,x.PreviousYen,x.PreviousDollar,
                    activity==null?(decimal?)null:activity.Count,(decimal?)x.Done,activity==null?(decimal?)null:activity.Days,
                    x.PerDay(x.Yen),x.PerDay(x.Dollar),Activity.Period(target.AddMonths(1)),x.NextYen,x.NextDollar,x.Reason,
                    Renewal.Format(x.RenewalDay),x.Upcoming,Renewal.Format(x.CancelDay),x.Tags});
            }
            return rows;
        }
        static string Plain(string s)
        {
            return Regex.Replace(s??"", @"[\p{C}\p{Zl}\p{Zp}]", " ");
        }
        static string CsvCell(object value)
        {
            if(value==null)return "";
            if(value is decimal)return ((decimal)value).ToString("0.######",Activity.Iso);
            string s=Plain((string)value);
            if(Regex.IsMatch(s,@"\A\s*[=+\-@＝＋－＠]"))s="'"+s;
            return "\""+s.Replace("\"","\"\"")+"\"";
        }
        internal static byte[] Csv(List<object[]> rows)
        {
            var csv=new StringBuilder("\uFEFF");
            foreach(var row in rows)csv.Append(string.Join(",",row.Select(CsvCell))).Append("\r\n");
            return new UTF8Encoding(false,true).GetBytes(csv.ToString());
        }
        static PackagePart Part(Package package,string name,string type)
        {
            return package.CreatePart(new Uri("/xl/"+name,UriKind.Relative),"application/vnd.openxmlformats-officedocument.spreadsheetml."+type+"+xml",CompressionOption.Normal);
        }
        static XmlWriter Writer(PackagePart part)
        {
            return XmlWriter.Create(part.GetStream(FileMode.Create,FileAccess.Write),new XmlWriterSettings{Encoding=new UTF8Encoding(false),CloseOutput=true});
        }
        static void Styles(PackagePart style)
        {
            const string xml=@"<styleSheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'>
<fonts count='2'><font><sz val='11'/><name val='Yu Gothic UI'/></font><font><b/><sz val='11'/><color rgb='FFFFFFFF'/><name val='Yu Gothic UI'/></font></fonts>
<fills count='3'><fill><patternFill patternType='none'/></fill><fill><patternFill patternType='gray125'/></fill><fill><patternFill patternType='solid'><fgColor rgb='FF006F67'/><bgColor indexed='64'/></patternFill></fill></fills>
<borders count='1'><border><left/><right/><top/><bottom/><diagonal/></border></borders>
<cellStyleXfs count='1'><xf numFmtId='0' fontId='0' fillId='0' borderId='0'/></cellStyleXfs>
<cellXfs count='2'><xf numFmtId='0' fontId='0' fillId='0' borderId='0' xfId='0'/><xf numFmtId='0' fontId='1' fillId='2' borderId='0' xfId='0' applyFont='1' applyFill='1'/></cellXfs>
<cellStyles count='1'><cellStyle name='Normal' xfId='0' builtinId='0'/></cellStyles></styleSheet>";
            using(var s=style.GetStream(FileMode.Create,FileAccess.Write)){
                byte[] b=Encoding.UTF8.GetBytes(xml);
                s.Write(b,0,b.Length);
            }
        }
        internal static byte[] Excel(List<object[]> rows,bool comparison=false)
        {
            using(var stream=new MemoryStream()){
                using(var pkg=Package.Open(stream,FileMode.Create,FileAccess.ReadWrite)){
                    var book=Part(pkg,"workbook.xml","sheet.main");
                    var sheet=Part(pkg,"worksheets/sheet1.xml","worksheet");
                    var style=Part(pkg,"styles.xml","styles");
                    pkg.CreateRelationship(new Uri("xl/workbook.xml",UriKind.Relative),TargetMode.Internal,Rel+"/officeDocument","rId1");
                    book.CreateRelationship(new Uri("worksheets/sheet1.xml",UriKind.Relative),TargetMode.Internal,Rel+"/worksheet","rId1");
                    book.CreateRelationship(new Uri("styles.xml",UriKind.Relative),TargetMode.Internal,Rel+"/styles","rId2");
                    Styles(style);
                    using(var xml=Writer(book)){
                        xml.WriteStartElement("workbook",Main);xml.WriteAttributeString("xmlns","r",null,Rel);
                        xml.WriteStartElement("sheets",Main);xml.WriteStartElement("sheet",Main);
                        xml.WriteAttributeString("name",comparison?"費用比較と翌月の目安":"支払済みと本人登録");xml.WriteAttributeString("sheetId","1");
                        xml.WriteAttributeString("r","id",Rel,"rId1");
                        xml.WriteEndElement();xml.WriteEndElement();xml.WriteEndElement();
                    }
                    using(var xml=Writer(sheet)){
                        xml.WriteStartElement("worksheet",Main);
                        xml.WriteStartElement("sheetViews",Main);xml.WriteStartElement("sheetView",Main);xml.WriteAttributeString("workbookViewId","0");
                        xml.WriteStartElement("pane",Main);xml.WriteAttributeString("ySplit","1");xml.WriteAttributeString("topLeftCell","A2");
                        xml.WriteAttributeString("activePane","bottomLeft");xml.WriteAttributeString("state","frozen");
                        xml.WriteEndElement();xml.WriteEndElement();xml.WriteEndElement();
                        xml.WriteStartElement("cols",Main);
                        var widths=comparison?new[]{14,21,25,22,18,18,16,16,12,12,13,21,21,16,16,16,85,16,39,16,37}
                            :new[]{14,15,16,21,30,10,17,18,18,15,16,20,17,41,36};
                        for(int i=0;i<widths.Length;i++){
                            string index=(i+1).ToString(Activity.Iso);
                            xml.WriteStartElement("col",Main);xml.WriteAttributeString("min",index);xml.WriteAttributeString("max",index);
                            xml.WriteAttributeString("width",widths[i].ToString(Activity.Iso));xml.WriteAttributeString("customWidth","1");xml.WriteEndElement();
                        }
                        xml.WriteEndElement();xml.WriteStartElement("sheetData",Main);
                        for(int r=0;r<rows.Count;r++){
                            string index=(r+1).ToString(Activity.Iso);
                            xml.WriteStartElement("row",Main);xml.WriteAttributeString("r",index);
                            if(r==0){xml.WriteAttributeString("ht","23");xml.WriteAttributeString("customHeight","1");}
                            for(int c=0;c<rows[r].Length;c++){
                                var value=rows[r][c];if(value==null)continue;
                                xml.WriteStartElement("c",Main);xml.WriteAttributeString("r",((char)('A'+c)).ToString()+index);
                                if(r==0)xml.WriteAttributeString("s","1");
                                string display=value is decimal?((decimal)value).ToString("0.######",Activity.Iso):Plain((string)value);
                                if(value is decimal && display.Replace(".","").Length<=15)xml.WriteElementString("v",Main,display);
                                else{
                                    xml.WriteAttributeString("t","inlineStr");xml.WriteStartElement("is",Main);
                                    xml.WriteElementString("t",Main,display);xml.WriteEndElement();
                                }
                                xml.WriteEndElement();
                            }
                            xml.WriteEndElement();
                        }
                        xml.WriteEndElement();xml.WriteStartElement("autoFilter",Main);xml.WriteAttributeString("ref",(comparison?"A1:U":"A1:O")+rows.Count.ToString(Activity.Iso));
                        xml.WriteEndElement();xml.WriteEndElement();
                    }
                }
                return stream.ToArray();
            }
        }
        internal static void Save(string path,byte[] bytes)
        {
            SaveLocal(path,bytes,false);
        }
        internal static void SaveReport(string path,byte[] bytes)
        {
            if(String.Equals(Path.GetExtension(path),".pdf",StringComparison.OrdinalIgnoreCase) &&
                (bytes==null || bytes.Length<1024 || System.Text.Encoding.ASCII.GetString(bytes,0,5)!="%PDF-"))throw new IOException();
            SaveLocal(path,bytes,true);
        }
        static void SaveLocal(string path,byte[] bytes,bool report)
        {
            if(!Regex.IsMatch(path,@"\A[A-Za-z]:\\") || Path.GetFullPath(path)!=path || path.Substring(3).Contains(":") ||
               !Regex.IsMatch(path,report?@"\.(?:html|csv|pdf)\z":@"\.(?:xlsx|csv)\z",RegexOptions.IgnoreCase) || new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)throw new IOException();
            for(var dir=Directory.GetParent(path);dir!=null;dir=dir.Parent)
                if((dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
            using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))file.Write(bytes,0,bytes.Length);
        }
    }
}
