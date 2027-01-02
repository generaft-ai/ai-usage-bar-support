using System;
using System.Linq;
namespace UsageSessions
{
    internal static class AntigravityTests
    {
        static void Check(bool yes,string label){ if(!yes) throw new Exception(label); Console.WriteLine("PASS "+label); }
        static byte[] Record(byte outer,byte inner,string model)
        {
            byte[] data=System.Text.Encoding.ASCII.GetBytes(model);
            return new byte[]{outer,(byte)(data.Length+3),inner,1,(byte)data.Length}.Concat(data).ToArray();
        }
        static string Read(byte[] data){return Antigravity.ReadModel(data.Length,i=>data[i]);}
        static void GenerationChecks()
        {
            string model="gemini-4-carbon-medium";
            var value=System.Text.Encoding.ASCII.GetBytes(model);
            // gen_metadata field 3 contains an unrelated field 13, then
            // model field 28. A separate field 1 must never be read.
            var header=new byte[]{18,1,0,26,(byte)(value.Length+9),8,1,106,2,65,66,226,1,(byte)value.Length};
            var bytes=header.Concat(value).Concat(new byte[]{10,4,1,2,3,4}).ToArray();
            string id=Antigravity.ReadModel(bytes.Length,i=>{
                if(i==2 || i==9 || i==10 || i>=bytes.Length-6)throw new Exception("unrelated payload read");
                return bytes[i];
            });
            var r=new Row();
            Antigravity.SetModel(r,id);
            Check(r.Model==model && r.Effort=="medium" && r.EffortSource=="モデル名の末尾" && r.ModelSource!="","latest generation ID and explicit effort");
            r=new Row();
            Antigravity.SetModel(r,"gemini-4-hydrogen-tiered-high");
            Check(r.Effort=="high","tiered variant");
            r=new Row();
            Antigravity.SetModel(r,"gemini-3.8-flash");
            Check(r.Effort=="" && r.Model!="","no effort from a family name");
            for(int size=0;size<bytes.Length-6;size++){
                var truncated=bytes.Take(size).ToArray();
                if(Antigravity.ReadModel(size,i=>truncated[i])!="")throw new Exception("truncated model accepted");
            }
            bytes[3]=10;
            Check(Antigravity.ReadModel(bytes.Length,i=>bytes[i])=="","model in unrelated payload ignored");
            bytes[3]=26;
            bytes[header.Length+4]=32;
            Check(Antigravity.ReadModel(bytes.Length,i=>bytes[i])=="" && Antigravity.ReadModel(1000,i=>-1)=="" &&
                Antigravity.ReadModel(1000,i=>255)=="","invalid ID, unavailable bytes and malformed length");
            var fallback=Record(10,154,"gemini-neon");
            var primary=Record(26,226,"gemini-helium-high");
            Check(Read(fallback)=="gemini-neon" && Read(new byte[]{26,2,8,1}.Concat(fallback).ToArray())=="gemini-neon",
                "same generation fallback only when model absent");
            Check(Read(fallback.Concat(primary).ToArray())=="gemini-helium-high" &&
                Read(primary.Concat(fallback).ToArray())=="gemini-helium-high","prefer primary regardless of field order");
            Check(Read(Record(10,226,"gemini-neon"))=="" && Read(Record(26,154,"gemini-neon"))=="" &&
                Read(fallback.Concat(Record(26,226,"invalid")).ToArray())=="" &&
                Read(fallback.Concat(new byte[]{26,50,8}).ToArray())=="","wrong path and damaged primary cannot borrow a model");
            var scalar=new byte[]{8,255,255,255,255,255,255,255,255,255,1};
            Check(Read(scalar.Concat(primary).ToArray())=="gemini-helium-high","skip 64-bit varint");
            scalar[10]=2;
            Check(Read(scalar.Concat(primary).ToArray())=="","reject varint overflow");
            r=new Row();
            Antigravity.SetModel(r,Read(fallback));
            Check(r.Model=="gemini-neon" && r.Effort=="","no assumed strength on Neon");
            r=new Row();
            Antigravity.SetModel(r,Read(Record(26,226,"gemini-4-neon-xhigh")));
            Check(r.Model=="gemini-4-neon-xhigh" && r.Effort=="xhigh","explicit xhigh");
        }
        static int Main(string[] args)
        {
            try
            {
                GenerationChecks();
                DateTime now=new DateTime(2026,1,1,12,0,0,DateTimeKind.Utc);
                string sample=@"{'status':'success','num_turns':0,'command':{'name':'usage','data':{'groups':[
                    {'name':'Gemini models','buckets':[
                        {'window':'5h','remaining_fraction':0.45,'reset_time':'2026-01-01T12:15:00.123456789Z'},
                        {'window':'weekly','remaining_fraction':1},
                        {'window':'weekly','remaining_fraction':0.3}]},
                    {'name':'Claude and GPT models','buckets':[
                        {'window':'weekly','remaining_fraction':0},
                        {'window':'5h','remaining_fraction':2},
                        {'window':'daily','remaining_fraction':1,'reset_time':'2026-01-01T04:00:00Z'},
                        {'window':'monthly','remaining_count':10}]}]}}}".Replace('\'','"');
                var values=Antigravity.Parse(sample,now);
                Check(values.Count==3 && values[0].Remaining==45 && values[1].Remaining==100 && values[2].Remaining==0,"remaining fractions, duplicates, no assumptions for counts");
                Check(values[0].ResetUtc>now && values[0].ResetUtc.Minute==15 && values[1].ResetUtc==DateTime.MinValue,"reset timestamps");
                Check(values[0].Label=="Gemini 5時間" && values[2].Label=="Claude/GPT 週間","group labels");
                Check(Antigravity.Parse(sample.Replace("success","error"),now).Count==0 &&
                      Antigravity.Parse(sample.Replace("usage","chat"),now).Count==0 &&
                      Antigravity.Parse(sample.Replace("turns\":0","turns\":1"),now).Count==0,"reject failed or unrelated command");
                Check(Antigravity.State("CASCADE_RUN_STATUS_RUNNING",false,true,now,now)=="作業中" &&
                      Antigravity.State("CASCADE_RUN_STATUS_RUNNING",false,true,now.AddHours(-1),now)=="不明" &&
                      Antigravity.State("CASCADE_RUN_STATUS_IDLE",false,false,now,now)=="待機" &&
                      Antigravity.State("CASCADE_RUN_STATUS_IDLE",true,false,now,now)=="中断","state and stale handling");
                if(args.Contains("--live"))
                {
                    var rows=Antigravity.Scan();
                    Console.WriteLine("sessions="+rows.Count+" unique="+rows.Select(x=>x.Id).Distinct().Count()+" idle="+rows.Count(x=>x.State=="待機"));
                    Check(rows.Count>0 && rows.All(x=>x.Provider=="Antigravity" && x.Title.Length>0 && x.Utc.Year>=2000),"local summary index");
                    string status;
                    var live=Antigravity.Probe(out status);
                    Console.WriteLine("allowances="+live.Count+" reset_known="+live.Count(x=>x.ResetUtc!=DateTime.MinValue)+" status="+status);
                    Check(live.Count>0 && live.All(x=>x.Provider=="Antigravity" && x.Remaining>=0 && x.Remaining<=100 && x.Fresh(DateTime.UtcNow)),"official usage");
                    Check(rows.Count==Antigravity.Scan().Count,"session count stable");
                }
                return 0;
            }
            catch (Exception e) {Console.WriteLine("FAIL "+e.GetType().Name+" "+e.Message);return 1;}
        }
    }
}
