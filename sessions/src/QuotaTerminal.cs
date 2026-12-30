using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace UsageSessions
{
    // A private Windows pseudoconsole. No shell, inherited handles or log files.
    internal sealed class QuotaTerminal : IDisposable
    {
        const int OutputLimit=262144, InputLimit=16384;
        const uint Suspended=4, ExtendedStartup=0x80000, KillOnClose=0x2000;
        readonly object gate=new object();
        readonly StringBuilder output=new StringBuilder();
        readonly Queue<string> pending=new Queue<string>();
        int queued;
        bool disposed, stopWriter, writerDone;
        IntPtr process, job, console;
        Thread reader, writer;

        [StructLayout(LayoutKind.Sequential)]
        struct Size { internal short X,Y; }
        [StructLayout(LayoutKind.Sequential)]
        struct Startup
        {
            internal int cb;
            internal IntPtr reserved, desktop, title;
            internal int x,y,width,height,xCount,yCount,fill,flags;
            internal short show,reserved2;
            internal IntPtr reservedBytes,stdin,stdout,stderr,attributes;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct ProcessInfo { internal IntPtr process, thread; internal uint pid, tid; }
        [StructLayout(LayoutKind.Sequential)]
        struct JobLimits
        {
            internal long perProcessTime, perJobTime;
            internal uint flags;
            internal UIntPtr minSet, maxSet;
            internal uint active;
            internal UIntPtr affinity;
            internal uint priority, schedule;
            internal ulong readOps,writeOps,otherOps,readBytes,writeBytes,otherBytes;
            internal UIntPtr processMemory,jobMemory,peakProcess,peakJob;
        }
        const string Kernel="kernel32.dll";
        [DllImport(Kernel,SetLastError=true)] static extern bool CreatePipe(out IntPtr r,out IntPtr w,IntPtr attrs,int size);
        [DllImport(Kernel)] static extern int CreatePseudoConsole(Size size,IntPtr input,IntPtr output,uint flags,out IntPtr hp);
        [DllImport(Kernel)] static extern void ClosePseudoConsole(IntPtr hp);
        [DllImport(Kernel,SetLastError=true)] static extern bool InitializeProcThreadAttributeList(IntPtr list,int count,int flags,ref IntPtr size);
        [DllImport(Kernel,SetLastError=true)] static extern bool UpdateProcThreadAttribute(IntPtr list,int flags,IntPtr attr,IntPtr value,IntPtr bytes,IntPtr old,IntPtr returned);
        [DllImport(Kernel)] static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport(Kernel,CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CreateProcessW(string app,StringBuilder command,IntPtr attrs,IntPtr threadAttrs,bool inherit,uint flags,IntPtr env,string cwd,ref Startup startup,out ProcessInfo info);
        [DllImport(Kernel,SetLastError=true)] static extern IntPtr CreateJobObjectW(IntPtr attrs,IntPtr name);
        [DllImport(Kernel,SetLastError=true)] static extern bool SetInformationJobObject(IntPtr job,int kind,ref JobLimits limits,int size);
        [DllImport(Kernel,SetLastError=true)] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
        [DllImport(Kernel,SetLastError=true)] static extern uint ResumeThread(IntPtr thread);
        [DllImport(Kernel)] static extern bool TerminateProcess(IntPtr process,uint code);
        [DllImport(Kernel)] static extern uint WaitForSingleObject(IntPtr handle,uint ms);
        [DllImport(Kernel)] static extern bool CloseHandle(IntPtr h);
        [DllImport(Kernel)] static extern bool ReadFile(IntPtr h,[Out] byte[] buffer,int max,out int count,IntPtr async);
        [DllImport(Kernel)] static extern bool WriteFile(IntPtr h,byte[] buffer,int max,out int count,IntPtr async);
        static void Check(bool ok) { if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error()); }
        static void Close(ref IntPtr handle)
        {
            if(handle!=IntPtr.Zero) { CloseHandle(handle); handle=IntPtr.Zero; }
        }
        static Thread Start(ThreadStart method)
        {
            var t=new Thread(method){IsBackground=true};
            t.Start();
            return t;
        }

        // args is the already-quoted portion following argv[0].
        internal QuotaTerminal(string exe,string args,string cwd):this(exe,args,cwd,null){}
        internal QuotaTerminal(string exe,string args,string cwd,IDictionary<string,string> env)
        {
            if(String.IsNullOrWhiteSpace(exe) || exe.Length<4 || !Char.IsLetter(exe[0]) ||
                exe[1]!=':' || (exe[2]!='\\' && exe[2]!='/') || exe.IndexOf('"')>=0)
                throw new ArgumentException("A local absolute executable path is required.","exe");
            exe=Path.GetFullPath(exe);
            if(!File.Exists(exe)) throw new FileNotFoundException("CLI executable not found.");
            if(args!=null && args.IndexOf('\0')>=0) throw new ArgumentException("Invalid command line.");
            IntPtr inRead=IntPtr.Zero,inWrite=IntPtr.Zero,outRead=IntPtr.Zero,outWrite=IntPtr.Zero;
            IntPtr attributes=IntPtr.Zero,length=IntPtr.Zero;
            bool initialized=false, success=false;
            ProcessInfo child=new ProcessInfo();
            try
            {
                job=CreateJobObjectW(IntPtr.Zero,IntPtr.Zero);
                Check(job!=IntPtr.Zero);
                var limits=new JobLimits{flags=KillOnClose};
                Check(SetInformationJobObject(job,9,ref limits,Marshal.SizeOf(typeof(JobLimits))));
                Check(CreatePipe(out inRead,out inWrite,IntPtr.Zero,0));
                Check(CreatePipe(out outRead,out outWrite,IntPtr.Zero,0));
                IntPtr readEnd=outRead, writeEnd=inWrite;
                reader=Start(delegate { Drain(readEnd); });
                outRead=IntPtr.Zero;
                writer=Start(delegate { Send(writeEnd); });
                inWrite=IntPtr.Zero;
                int hr=CreatePseudoConsole(new Size{X=132,Y=44},inRead,outWrite,0,out console);
                if(hr<0) Marshal.ThrowExceptionForHR(hr);
                InitializeProcThreadAttributeList(IntPtr.Zero,1,0,ref length);
                Check(length!=IntPtr.Zero);
                attributes=Marshal.AllocHGlobal(length);
                Check(InitializeProcThreadAttributeList(attributes,1,0,ref length));
                initialized=true;
                Check(UpdateProcThreadAttribute(attributes,0,(IntPtr)0x20016,console,(IntPtr)IntPtr.Size,IntPtr.Zero,IntPtr.Zero));
                // STARTF_USESTDHANDLES + null handles lets ConPTY initialize the standard
                // streams even when the caller's console output is redirected to a pipe.
                var si=new Startup{cb=Marshal.SizeOf(typeof(Startup)), attributes=attributes,flags=0x100};
                var command=new StringBuilder("\""+exe+"\""+(String.IsNullOrEmpty(args) ? "" : " "+args));
                IntPtr block=IntPtr.Zero;
                try{
                    if(env!=null){
                        var vars=new StringBuilder();
                        foreach(var entry in new SortedDictionary<string,string>(env,StringComparer.OrdinalIgnoreCase)){
                            if(String.IsNullOrEmpty(entry.Key) || entry.Key.Contains("=") || entry.Key.Contains("\0") ||
                               entry.Value==null || entry.Value.Contains("\0"))throw new ArgumentException("Invalid environment");
                            vars.Append(entry.Key).Append('=').Append(entry.Value).Append('\0');
                        }
                        block=Marshal.StringToHGlobalUni(vars.ToString());
                    }
                    Check(CreateProcessW(exe,command,IntPtr.Zero,IntPtr.Zero,false,Suspended|ExtendedStartup|(env==null?0u:0x400u),
                        block,cwd,ref si,out child));
                }finally{if(block!=IntPtr.Zero)Marshal.FreeHGlobal(block);}
                process=child.process;
                Check(AssignProcessToJobObject(job,process));
                Check(ResumeThread(child.thread)!=UInt32.MaxValue);
                success=true;
            }
            finally
            {
                if(initialized) DeleteProcThreadAttributeList(attributes);
                if(attributes!=IntPtr.Zero) Marshal.FreeHGlobal(attributes);
                Close(ref child.thread);
                Close(ref inRead); Close(ref outWrite); Close(ref inWrite); Close(ref outRead);
                if(!success)
                {
                    if(process!=IntPtr.Zero) TerminateProcess(process,1);
                    Dispose();
                }
            }
        }

        void Drain(IntPtr h)
        {
            var bytes=new byte[8192];
            var chars=new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
            var decoder=Encoding.UTF8.GetDecoder();
            try
            {
                int n;
                while(ReadFile(h,bytes,bytes.Length,out n,IntPtr.Zero) && n>0)
                {
                    int c=decoder.GetChars(bytes,0,n,chars,0,false);
                    lock(gate)
                    {
                        if(output.Length+c>OutputLimit) output.Remove(0,output.Length-OutputLimit/2);
                        output.Append(chars,0,c);
                    }
                }
            }
            finally { Close(ref h); }
        }
        void Send(IntPtr h)
        {
            try
            {
                for(;;)
                {
                    string keys;
                    lock(gate)
                    {
                        while(!stopWriter && pending.Count==0) Monitor.Wait(gate);
                        if(stopWriter) return;
                        keys=pending.Dequeue(); queued-=keys.Length;
                    }
                    byte[] bytes=Encoding.UTF8.GetBytes(keys);
                    int sent;
                    if(!WriteFile(h,bytes,bytes.Length,out sent,IntPtr.Zero) || sent!=bytes.Length) return;
                }
            }
            finally
            {
                Close(ref h);
                lock(gate) { writerDone=true; }
            }
        }
        internal string Read()
        {
            lock(gate)
            {
                string value=output.ToString();
                output.Length=0;
                return value;
            }
        }
        internal void Write(string keys)
        {
            if(String.IsNullOrEmpty(keys)) return;
            lock(gate)
            {
                if(disposed || writerDone) throw new ObjectDisposedException("QuotaTerminal");
                if(keys.Length>InputLimit-queued) throw new IOException("Terminal input queue full.");
                Enqueue(keys);
            }
        }
        void Enqueue(string keys)
        {
            pending.Enqueue(keys); queued+=keys.Length;
            Monitor.PulseAll(gate);
        }
        internal bool Running
        {
            get { lock(gate) return !disposed && process!=IntPtr.Zero && WaitForSingleObject(process,0)==258; }
        }
        public void Dispose()
        {
            lock(gate)
            {
                if(disposed) return;
                disposed=true;
            }
            // Let an explicit exit sequence finish, then offer Ctrl+C before closing our job.
            if(process!=IntPtr.Zero && WaitForSingleObject(process,250)==258)
            {
                lock(gate) { if(!writerDone && queued<InputLimit) Enqueue("\x03"); }
                WaitForSingleObject(process,500);
            }
            lock(gate)
            {
                stopWriter=true;
                pending.Clear();
                Monitor.PulseAll(gate);
            }
            Close(ref job);
            Close(ref process);
            // On older Windows builds ClosePseudoConsole waits for the output pipe to drain.
            if(console!=IntPtr.Zero)
            {
                IntPtr hp=console; console=IntPtr.Zero;
                Start(delegate { ClosePseudoConsole(hp); }).Join(1200);
            }
            if(writer!=null) writer.Join(300);
            if(reader!=null) reader.Join(300);
            GC.SuppressFinalize(this);
        }
    }
}
