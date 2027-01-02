using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace UsageSessions
{
    // Muse Desktop keeps a single recent page of the account's main thread.
    // It is one conversation, even when it spans days or has older messages.
    // This reader is for the local graph only. Never enumerate WebView profiles.
    internal static class MuseActivity
    {
        const int MaxSize=4*1024*1024;
        const string FileName="chat-main-transcript.bin";
        static readonly Regex Source=new Regex(@"\A[a-zA-Z0-9._-]+:[a-z]+://[a-zA-Z0-9.-]+/:chat\.history:[1-9][0-9]{0,3}:messages\z");
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);

        internal static List<Row> Scan(){
            return ScanAt(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Packages\Facebook.Muse_8xx8rvfyw5nnt\LocalState\HatchEmbedDurableCache"),DateTime.UtcNow);
        }

        static byte[] Read(string directory){
            if(!Regex.IsMatch(directory??"",@"\A[A-Za-z]:[\\/]") || directory.IndexOf(':',2)>=0)return null;
            var dir=new DirectoryInfo(directory);
            if(new DriveInfo(dir.Root.FullName).DriveType!=DriveType.Fixed)return null;
            const FileAttributes blocked=FileAttributes.ReparsePoint|FileAttributes.Offline;
            var chain=new Stack<DirectoryInfo>();
            for(var d=dir;d!=null;d=d.Parent)chain.Push(d);
            foreach(var d in chain)if(!d.Exists || (d.Attributes&blocked)!=0)return null;
            var file=new FileInfo(Path.Combine(dir.FullName,FileName));
            if(!file.Exists || (file.Attributes&blocked)!=0)return null;
            using(var input=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long size=input.Length;
                if(size<=0 || size>MaxSize)return null;
                byte[] buffer=new byte[(int)size];
                for(int n=0;n<buffer.Length;){
                    int count=input.Read(buffer,n,buffer.Length-n);
                    if(count==0)return null;
                    n+=count;
                }
                return ProtectedData.Unprotect(buffer,null,DataProtectionScope.CurrentUser);
            }
        }

        static Row Parse(byte[] data,DateTime now){
            // v7 uses a 16-hex-digit header, LF, then the JSON snapshot.
            if(data.Length<19 || data[16]!=10 || !Regex.IsMatch(Utf8.GetString(data,0,16),@"\A[0-9A-Fa-f]{16}\z"))return null;
            var json=new JavaScriptSerializer{MaxJsonLength=MaxSize,RecursionLimit=32};
            var doc=json.DeserializeObject(Utf8.GetString(data,17,data.Length-17)) as Map;
            if(!Object.Equals(Feeds.Get(doc,"schemaVersion"),7))return null;
            string source=Feeds.Get(doc,"sourceKey") as string, cache=Feeds.Get(doc,"cacheKey") as string;
            if(source==null || source.Length>512 || !Source.IsMatch(source) || cache==null || cache.Length>545 ||
                !Regex.IsMatch(cache,@"\A[0-9]{1,32}\x00") || cache.Substring(cache.IndexOf('\0')+1)!=source)return null;
            var ids=Feeds.Get(doc,"messageIds") as object[];
            var messages=Feeds.Get(doc,"messagesById") as Map;
            if(ids==null || ids.Length>9999 || messages==null)return null;
            DateTime latest=DateTime.MinValue;
            bool hasTurn=false;
            foreach(var raw in ids){
                string id=raw as string;
                if(String.IsNullOrWhiteSpace(id) || id.Length>256)continue;
                var m=Feeds.Get(messages,id) as Map;
                if(Feeds.Get(m,"id") as string!=id || Feeds.Get(m,"messageId") as string!=id ||
                    Object.Equals(Feeds.Get(m,"presentationCarrier"),true))continue;
                DateTime ts;
                if(!DateTime.TryParseExact(Feeds.Get(m,"createdAt") as string,"yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
                    CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out ts) ||
                    ts.Year<1970 || ts>now.AddMinutes(2))continue;
                string role=Feeds.Get(m,"role") as string;
                if(role=="user" && Feeds.Get(m,"deliveryStatus") as string=="sent")hasTurn=true;
                else if(role=="assistant" && Object.Equals(Feeds.Get(m,"isTextStreaming"),false) &&
                    !String.IsNullOrWhiteSpace(Feeds.Get(m,"rootMessageExecutionId") as string)){
                    // A long turn may have pushed the original user message
                    // outside this page. Only a linked reply can then qualify.
                    if(!String.IsNullOrWhiteSpace(Feeds.Get(m,"replyToMessageId") as string))hasTurn=true;
                }else continue;
                if(ts>latest)latest=ts;
            }
            if(!hasTurn)return null;
            // Keep only an opaque local key. The page size, revision, messages
            // and observed time are not part of the thread identity.
            string key=cache.Substring(0,cache.LastIndexOf(":chat.history:",StringComparison.Ordinal));
            using(var hash=SHA256.Create()){
                string digest=BitConverter.ToString(hash.ComputeHash(Utf8.GetBytes(key))).Replace("-","");
                return new Row{Provider="Muse",Id="muse:main:"+digest,Utc=latest,Title="Muse メイン会話",
                    State="不明",Model="",Detail="Windows 版のメイン会話に残る直近の送受信"};
            }
        }

        internal static List<Row> ScanAt(string directory,DateTime now){
            var rows=new List<Row>();
            byte[] data=null;
            try{
                data=Read(directory);
                if(data!=null){
                    var row=Parse(data,now);
                    if(row!=null)rows.Add(row);
                }
            }
            catch(IOException){}
            catch(UnauthorizedAccessException){}
            catch(CryptographicException){}
            catch(ArgumentException){}
            catch(InvalidOperationException){}
            catch(FormatException){}
            catch(OverflowException){}
            catch(NotSupportedException){}
            finally{if(data!=null)Array.Clear(data,0,data.Length);}
            return rows;
        }
    }
}
