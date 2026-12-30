using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace UsageSessions
{
    // Sealed files use Windows CNG AES-256-GCM. Each file gets a new 96-bit
    // random nonce and a full 128-bit authentication tag. No keys in invitations.
    internal static class ShareProtection
    {
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        const string Prefix="AUBK1.";
        const string Header="{\"schema\":\"ai-usage-bar.gcm\",\"version\":1,\"sealed\":\"";
        const string Trailer="\"}";
        const int KeySize=32,NonceSize=12,TagSize=16,CheckSize=5;
        static readonly byte[] Context=Utf8.GetBytes("AIUsageBar.Sessions/Share/AES-256-GCM/1");
        static byte[] RandomBytes(int size)
        {
            var buf=new byte[size];
            using(var gen=RandomNumberGenerator.Create())gen.GetBytes(buf);
            return buf;
        }
        static void Clear(byte[] buf){if(buf!=null)Array.Clear(buf,0,buf.Length);}
        static string Encode(byte[] b)
        {
            return Convert.ToBase64String(b).Replace('+','-').Replace('/','_').TrimEnd('=');
        }
        static byte[] Decode(string s)
        {
            string input=s.Replace('-','+').Replace('_','/');
            byte[] result=Convert.FromBase64String(input.PadRight((s.Length+3)/4*4,'='));
            if(Encode(result)!=s){Clear(result);throw new FormatException();}
            return result;
        }
        static string Label(byte[] key)
        {
            using(var hash=SHA256.Create())
            {
                var digest=hash.ComputeHash(key);
                return BitConverter.ToString(digest,0,CheckSize).Replace("-","");
            }
        }
        static byte[] Secret(string token)
        {
            if(token==null || token.Length!=Prefix.Length+43+1+CheckSize*2 ||
                !token.StartsWith(Prefix,StringComparison.Ordinal))throw new FormatException();
            var key=Decode(token.Substring(Prefix.Length,43));
            if(key.Length!=KeySize || token!=Prefix+Encode(key)+"."+Label(key))
            {Clear(key);throw new FormatException();}
            return key;
        }
        internal static string Generate()
        {
            byte[] key=RandomBytes(KeySize);
            try{return Prefix+Encode(key)+"."+Label(key);}
            finally{Clear(key);}
        }
        internal static string Fingerprint(string token)
        {
            var key=Secret(token);
            try{return Label(key);}
            finally{Clear(key);}
        }
        internal static bool Valid(string token)
        {
            try{Fingerprint(token);return true;}catch(FormatException){return false;}
        }
        internal static string ProtectSettings(string root,string content)
        {
            var bytes=Utf8.GetBytes(content);
            try{return Convert.ToBase64String(ProtectedData.Protect(bytes,Scope(root),DataProtectionScope.CurrentUser));}
            finally{Clear(bytes);}
        }
        internal static string ReadSettings(string root,string box)
        {
            byte[] bytes=null;
            try
            {
                bytes=ProtectedData.Unprotect(Convert.FromBase64String(box),Scope(root),DataProtectionScope.CurrentUser);
                return Utf8.GetString(bytes);
            }
            catch(Exception){throw new FormatException("受け取り設定の保護を確認できません。");}
            finally{Clear(bytes);}
        }
        static byte[] Scope(string root)
        {
            return Utf8.GetBytes("AIUsageBar.Sessions/Share/Peers/2\n"+Environment.MachineName+"\n"+Path.GetFullPath(root).TrimEnd('\\').ToUpperInvariant());
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Auth
        {
            public int Size,Version;
            public IntPtr Nonce; public int NonceLength;
            public IntPtr AuthData; public int AuthLength;
            public IntPtr Tag; public int TagLength;
            public IntPtr Mac; public int MacLength,Aad;
            public long Data; public int Flags;
        }
        [DllImport("bcrypt.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int BCryptOpenAlgorithmProvider(out IntPtr algorithm,string name,string implementation,int flags);
        [DllImport("bcrypt.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int BCryptSetProperty(IntPtr obj,string name,byte[] data,int length,int flags);
        [DllImport("bcrypt.dll")]
        static extern int BCryptGenerateSymmetricKey(IntPtr algorithm,out IntPtr handle,IntPtr obj,int objSize,byte[] secret,int length,int flags);
        [DllImport("bcrypt.dll")]
        static extern int BCryptEncrypt(IntPtr key,byte[] plain,int length,ref Auth auth,IntPtr iv,int size,[Out] byte[] cipher,int capacity,out int written,int flags);
        [DllImport("bcrypt.dll")]
        static extern int BCryptDecrypt(IntPtr key,byte[] cipher,int length,ref Auth auth,IntPtr iv,int size,[Out] byte[] plain,int capacity,out int written,int flags);
        [DllImport("bcrypt.dll")]
        static extern int BCryptCloseAlgorithmProvider(IntPtr algorithm,int flags);
        [DllImport("bcrypt.dll")]
        static extern int BCryptDestroyKey(IntPtr key);
        static void Verify(int status){if(status!=0)throw new CryptographicException();}
        static byte[] Transform(bool encrypt,byte[] key,byte[] nonce,byte[] tag,byte[] input)
        {
            if(key.Length!=KeySize || nonce.Length!=NonceSize || tag.Length!=TagSize || input.Length==0)throw new FormatException();
            IntPtr algorithm=IntPtr.Zero,handle=IntPtr.Zero;
            GCHandle n=new GCHandle(),a=new GCHandle(),t=new GCHandle();
            byte[] result=new byte[input.Length];
            bool ok=false;
            try
            {
                Verify(BCryptOpenAlgorithmProvider(out algorithm,"AES",null,0));
                byte[] mode=Encoding.Unicode.GetBytes("ChainingModeGCM\0");
                Verify(BCryptSetProperty(algorithm,"ChainingMode",mode,mode.Length,0));
                Verify(BCryptGenerateSymmetricKey(algorithm,out handle,IntPtr.Zero,0,key,key.Length,0));
                n=GCHandle.Alloc(nonce,GCHandleType.Pinned);
                t=GCHandle.Alloc(tag,GCHandleType.Pinned);
                a=GCHandle.Alloc(Context,GCHandleType.Pinned);
                var auth=new Auth{Size=Marshal.SizeOf(typeof(Auth)),Version=1,Nonce=n.AddrOfPinnedObject(),NonceLength=nonce.Length,
                    AuthData=a.AddrOfPinnedObject(),AuthLength=Context.Length,Tag=t.AddrOfPinnedObject(),TagLength=tag.Length};
                int count=0;
                if(encrypt)Verify(BCryptEncrypt(handle,input,input.Length,ref auth,IntPtr.Zero,0,result,result.Length,out count,0));
                else Verify(BCryptDecrypt(handle,input,input.Length,ref auth,IntPtr.Zero,0,result,result.Length,out count,0));
                if(count!=result.Length)throw new CryptographicException();
                ok=true;
                return result;
            }
            finally
            {
                if(!ok)Clear(result);
                if(n.IsAllocated)n.Free();
                if(a.IsAllocated)a.Free();
                if(t.IsAllocated)t.Free();
                if(handle!=IntPtr.Zero)BCryptDestroyKey(handle);
                if(algorithm!=IntPtr.Zero)BCryptCloseAlgorithmProvider(algorithm,0);
            }
        }
        internal static string Seal(string token,byte[] plain)
        {
            byte[] key=Secret(token);
            try
            {
                byte[] nonce=RandomBytes(NonceSize),tag=new byte[TagSize];
                var cipher=Transform(true,key,nonce,tag,plain);
                var bytes=new byte[NonceSize+TagSize+cipher.Length];
                Buffer.BlockCopy(nonce,0,bytes,0,NonceSize);
                Buffer.BlockCopy(tag,0,bytes,NonceSize,TagSize);
                Buffer.BlockCopy(cipher,0,bytes,NonceSize+TagSize,cipher.Length);
                return Header+Encode(bytes)+Trailer;
            }
            finally{Clear(key);}
        }
        internal static string Unseal(string token,string text)
        {
            byte[] key=null,plain=null;
            try
            {
                key=Secret(token);
                if(!text.StartsWith(Header,StringComparison.Ordinal) || !text.EndsWith(Trailer,StringComparison.Ordinal) ||
                    text.Length<=Header.Length+Trailer.Length || text.Length>Sharing.MaxBytes)throw new FormatException();
                var bytes=Decode(text.Substring(Header.Length,text.Length-Header.Length-Trailer.Length));
                if(bytes.Length<=NonceSize+TagSize)throw new FormatException();
                byte[] nonce=new byte[NonceSize],tag=new byte[TagSize],cipher=new byte[bytes.Length-NonceSize-TagSize];
                Buffer.BlockCopy(bytes,0,nonce,0,NonceSize);
                Buffer.BlockCopy(bytes,NonceSize,tag,0,TagSize);
                Buffer.BlockCopy(bytes,NonceSize+TagSize,cipher,0,cipher.Length);
                plain=Transform(false,key,nonce,tag,cipher);
                return Utf8.GetString(plain);
            }
            catch(Exception){throw new FormatException("暗号化された共有ファイルと鍵を確認してください。");}
            finally{Clear(key);Clear(plain);}
        }
    }
}
