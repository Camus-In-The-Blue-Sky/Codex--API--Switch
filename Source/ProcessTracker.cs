using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32.SafeHandles;

namespace CodexSwitch {
internal sealed class ServiceJob:IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct Limits {
        public long ProcessTime,JobTime;
        public uint Flags;
        public UIntPtr Min,Max;
        public uint Active;
        public UIntPtr Affinity;
        public uint Priority,Schedule;
        public ulong ReadOps,WriteOps,OtherOps,ReadBytes,WriteBytes,OtherBytes;
        public UIntPtr ProcessMemory,JobMemory,PeakProcess,PeakJob;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
    [DllImport("kernel32.dll")]static extern bool SetInformationJobObject(SafeFileHandle handle,int type,ref Limits limits,int size);
    [DllImport("kernel32.dll")]static extern bool AssignProcessToJobObject(SafeFileHandle handle,IntPtr process);
    [DllImport("kernel32.dll")]static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32.dll")]static extern bool TerminateProcess(IntPtr process,uint code);
    readonly SafeFileHandle handle;
    internal ServiceJob(){
        handle=CreateJobObject(IntPtr.Zero,null);
        var limits=new Limits{Flags=0x2000}; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if(handle.IsInvalid||!SetInformationJobObject(handle,9,ref limits,Marshal.SizeOf(typeof(Limits)))){
            Dispose();throw new Notice("Windows 无法创建服务进程组。");
        }
    }
    internal void Attach(IntPtr process,IntPtr thread){
        // The child is created suspended so even early descendants belong to this job.
        if(!AssignProcessToJobObject(handle,process)||ResumeThread(thread)==UInt32.MaxValue){
            TerminateProcess(process,1);throw new Notice("无法托管服务，已取消启动。");
        }
    }
    public void Dispose(){handle.Dispose();}
}
internal sealed class ProcessTracker:IDisposable {
    readonly Dictionary<Process,string> active=new Dictionary<Process,string>();
    internal void Track(int pid,string label){
        try{
            var process=Process.GetProcessById(pid);
            if(process.HasExited){process.Dispose();return;}
            active.Add(process,label+"   ·   PID "+pid);
        }catch(ArgumentException){}
    }
    internal string[] List(){
        foreach(var p in active.Keys.ToArray())if(p.HasExited){active.Remove(p);p.Dispose();}
        return active.Values.ToArray();
    }
    public void Dispose(){foreach(var p in active.Keys)p.Dispose();active.Clear();}
}
}