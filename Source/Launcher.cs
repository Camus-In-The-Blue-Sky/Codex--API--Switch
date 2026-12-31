using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CodexSwitch {
internal static class Platform {
    internal static readonly string User=Environment.GetEnvironmentVariable("USERPROFILE")??Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    internal static readonly string Local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string Original(out string origin){
        foreach(var scope in new[]{EnvironmentVariableTarget.Process,EnvironmentVariableTarget.User,EnvironmentVariableTarget.Machine}){
            var v=Environment.GetEnvironmentVariable("CODEX_HOME",scope);
            if(!string.IsNullOrWhiteSpace(v)){
                origin=scope==EnvironmentVariableTarget.Process?"进程环境":scope==EnvironmentVariableTarget.User?"用户环境":"系统环境";
                return Path.GetFullPath(Environment.ExpandEnvironmentVariables(v.Trim().Trim('"')));
            }
        }
        origin="默认目录";return Path.Combine(User,".codex");
    }
    internal static string RunReadOnly(string path,string args,string dir,string home,out int code,SortedDictionary<string,string> vars=null){
        var si=new ProcessStartInfo(path,args){UseShellExecute=false,WorkingDirectory=dir,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true};
        si.EnvironmentVariables.Clear();
        foreach(var x in vars??Clean(home))si.EnvironmentVariables[x.Key]=x.Value;
        using(var proc=Process.Start(si)){
            var output=proc.StandardOutput.ReadToEndAsync();
            var error=proc.StandardError.ReadToEndAsync();
            if(!proc.WaitForExit(12000)){proc.Kill();throw new Notice("本地检查超时。");}
            code=proc.ExitCode;error.Wait();return args=="--help"?output.Result+"\n"+error.Result:output.Result;
        }
    }
    internal static SortedDictionary<string,string> Clean(string home){
        var d=new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string key in ("SystemRoot SystemDrive windir ComSpec ProgramFiles ProgramFiles(x86) ProgramW6432 CommonProgramFiles CommonProgramFiles(x86) CommonProgramW6432 ProgramData PUBLIC ALLUSERSPROFILE APPDATA LOCALAPPDATA USERNAME USERDOMAIN USERPROFILE HOMEDRIVE HOMEPATH COMPUTERNAME TEMP TMP PATHEXT PATH PSModulePath PROCESSOR_ARCHITECTURE NUMBER_OF_PROCESSORS OS LANG TERM COLORTERM").Split(' ')){
            var s=Environment.GetEnvironmentVariable(key);if(!String.IsNullOrEmpty(s))d[key]=s;
        }
        d["CODEX_HOME"]=home;
        return d;
    }
    internal static string OutsideManagedHome(string dir,string root,ref string origin){
        if(dir.StartsWith(Path.Combine(root,"homes")+"\\",StringComparison.OrdinalIgnoreCase)){
            origin="忽略上级会话的隔离目录";return Path.Combine(User,".codex");
        }
        return dir;
    }
    internal static void CheckFolder(string dir){
        if(!Directory.Exists(dir))throw new Notice("请选择存在的项目文件夹。");
        for(var p=new DirectoryInfo(dir);p!=null;p=p.Parent){
            Store.Guard(p.FullName);
            if(p.FullName.Equals(dir,StringComparison.OrdinalIgnoreCase)){
                string sub=Path.Combine(p.FullName,".codex");
                Store.Guard(sub);
                if(File.Exists(Path.Combine(sub,"config.toml"))||File.Exists(Path.Combine(sub,"hooks.json")))
                    throw new Notice("所选目录有项目级配置或钩子，请选择干净的工作目录。");
            }
        }
    }
    internal static string DataRoot(string standard,string portable,out bool usingPortable){
        usingPortable=false;
        if(File.Exists(Path.Combine(portable,"catalog.dat"))){usingPortable=true;return portable;}
        if(CanWrite(standard))return standard;
        if(File.Exists(Path.Combine(standard,"catalog.dat"))){
            string staging=portable+".migrating-"+Guid.NewGuid().ToString("N").Substring(0,8);
            try{
                CopyData(standard,staging);
                if(Directory.Exists(portable))throw new IOException("portable data already exists");
                Directory.Move(staging,portable);
            }catch{
                try{if(Directory.Exists(staging))Directory.Delete(staging,true);}catch{}
                if(!File.Exists(Path.Combine(portable,"catalog.dat")))
                    throw new Notice("当前启动环境不能写入用户数据目录，也无法迁移到可写的便携数据目录。请把程序放到可写文件夹，或退出受限环境后重试。");
            }
            usingPortable=true;return portable;
        }
        Directory.CreateDirectory(portable);usingPortable=true;return portable;
    }
    internal static bool CanWrite(string dir){
        try{
            Directory.CreateDirectory(dir);
            string probe=Path.Combine(dir,".aids-write-"+Guid.NewGuid().ToString("N")+".tmp");
            using(var f=new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){f.WriteByte(0);}
            return true;
        }catch{return false;}
    }
    static void CopyData(string from,string to){
        Store.Guard(from);Directory.CreateDirectory(to);Store.Guard(to);
        foreach(string file in Directory.GetFiles(from)){
            File.Copy(file,Path.Combine(to,Path.GetFileName(file)),true);
        }
        foreach(string child in Directory.GetDirectories(from)){
            Store.Guard(child);
            FileAttributes attributes;
            try{attributes=File.GetAttributes(child);}catch{continue;}
            if((attributes&FileAttributes.ReparsePoint)!=0)continue;
            CopyData(child,Path.Combine(to,Path.GetFileName(child)));
        }
    }
}
internal class Installation {
    internal string DesktopFile="",Cli="",Desktop="",Version="未检测到",Extension="未检测到官方扩展",Flags="";
    internal bool App,Login,Strict;
    internal void Detect(string work,string cli="",string desktop=""){
        var paths=new List<string>();
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages")){
                foreach(var name in key.GetSubKeyNames().Where(n=>Regex.IsMatch(n,@"^OpenAI\.Codex_[0-9.]+_\w+__2p2nqsd0c76g0$")).OrderByDescending(n=>new Version(n.Split('_')[1]))){
                    using(var info=key.OpenSubKey(name)){
                        var path=info.GetValue("PackageRootFolder") as string;
                        if(path==null)continue;
                        if(Desktop=="")Desktop=name.Split('_')[1];
                        paths.Add(Path.Combine(path,@"app\resources\codex.exe"));
                    }
                }
            }
        }catch{}
        foreach(var d in (Environment.GetEnvironmentVariable("PATH")??"").Split(';')){
            try{var s=d.Trim('"',' ');if(Path.IsPathRooted(s))paths.Add(Path.Combine(s,"codex.exe"));}catch{}
        }
        paths.Add(Path.Combine(Platform.User,@".codex\bin\codex.exe"));
        foreach(var d in new[]{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"npm\node_modules\@openai\codex"),Path.Combine(Platform.User,@".local\share\codex")}){
            try{if(Directory.Exists(d))paths.AddRange(Directory.GetFiles(d,"codex.exe",SearchOption.AllDirectories));}catch{}
        }
        foreach(var d in new[]{".vscode",".vscode-insiders",".cursor",".windsurf"}){
            string root=Path.Combine(Platform.User,d,"extensions");
            try{
                if(Directory.Exists(root))foreach(var item in Directory.GetDirectories(root,"openai.chatgpt-*")){
                    var match=Regex.Match(Path.GetFileName(item),@"^openai\.chatgpt-([0-9.]+)",RegexOptions.IgnoreCase);
                    if(match.Success)Extension=d+"  "+match.Groups[1].Value+" · 仅检测";
                }
            }catch{}
        }
        if(cli!="")paths=new List<string>{cli};
        if(desktop!=""){
            DesktopFile=desktop;
            Desktop=File.Exists(desktop)?FileVersionInfo.GetVersionInfo(desktop).ProductVersion:"";
        }
        foreach(string path in paths.Distinct(StringComparer.OrdinalIgnoreCase)){
            try{
                if(!File.Exists(path)||!Publisher.OpenAI(path))continue;
                int code;
                var v=Platform.RunReadOnly(path,"--version",work,work,out code).Trim();
                if(code!=0||!Regex.IsMatch(v,@"\Acodex-cli [0-9a-zA-Z.-]+\z"))continue;
                var h=Platform.RunReadOnly(path,"--help",work,work,out code);
                if(code!=0)continue;
                Cli=path;Version=v.Substring(10);
                Strict=h.Contains("--strict-config");App=Regex.IsMatch(h,@"(?m)^\s+app\s+");Login=Regex.IsMatch(h,@"(?m)^\s+login\s+");
                Flags=(Login?"login  ":"")+(Strict?"--strict-config  ":"")+(h.Contains("--profile")?"--profile  ":"")+(App?"app":"");
                break;
            }catch{}
        }
    }
}
internal static class Publisher {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileTrust {internal uint size;[MarshalAs(UnmanagedType.LPWStr)]internal string path;internal IntPtr handle,subject;}
    [StructLayout(LayoutKind.Sequential)]
    struct Trust {internal uint size;internal IntPtr policy,client;internal uint ui,revoke,choice;internal IntPtr file;internal uint action;internal IntPtr state,url;internal uint flags,context;internal IntPtr settings;}
    [DllImport("wintrust.dll",ExactSpelling=true)]
    static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref Trust trust);
    internal static bool OpenAI(string path){return Signed(path,ClientKind.codex);}
    internal static bool Signed(string path,ClientKind kind){
        try{
            var f=new FileTrust{size=(uint)Marshal.SizeOf(typeof(FileTrust)),path=path};
            IntPtr ptr=Marshal.AllocHGlobal((int)f.size);
            Marshal.StructureToPtr(f,ptr,false);
            try{
                var t=new Trust{size=(uint)Marshal.SizeOf(typeof(Trust)),ui=2,choice=1,file=ptr,flags=0x1000};
                var id=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
                if(WinVerifyTrust(new IntPtr(-1),ref id,ref t)!=0)return false;
                using(var cert=new X509Certificate2(X509Certificate.CreateFromSignedFile(path))){
                    string n=cert.GetNameInfo(X509NameType.SimpleName,false);
                    if(kind==ClientKind.dsh)return n.Equals("Hangzhou DeepSeek Artificial Intelligence Co., Ltd.",StringComparison.OrdinalIgnoreCase);
                    if(kind==ClientKind.agy)return n=="Google LLC";
                    return n=="OpenAI OpCo, LLC"||n=="OpenAI, L.L.C."||n=="OpenAI, LLC";
                }
            }finally{Marshal.DestroyStructure(ptr,typeof(FileTrust));Marshal.FreeHGlobal(ptr);}
        }catch{return false;}
    }
}
internal static class Launch {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Startup {public int cb;public string reserved,desktop,title;public int x,y,w,h,xc,yc,fill,flags;public short show,pad;public IntPtr bytes,input,output,error;}
    [StructLayout(LayoutKind.Sequential)]
    struct Handles {public IntPtr process,thread;public uint pid,tid;}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcess(string app,StringBuilder command,IntPtr proc,IntPtr thread,bool inherit,uint flags,IntPtr env,string cwd,ref Startup startup,out Handles handles);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    internal static SortedDictionary<string,string> Prepare(Store store,Profile p,string dir,bool login){
        store.CheckLaunch(p);Platform.CheckFolder(dir);
        if(login&&p.Mode!="chat")throw new Notice("中转站和 API 模式不能启动账号登录。");
        var vars=NetworkPolicy.EnvironmentFor(store,p);
        if(p.Mode!="chat")vars.Add(p.Variable,store.GetKey(p));
        return vars;
    }
    internal static int Start(Installation c,Store store,Profile p,string dir,bool login){
        if(!Publisher.OpenAI(c.Cli))throw new Notice("CLI 不可用或发布者签名未通过验证。请检查安装。");
        if(login&&!c.Login)throw new Notice("此版本未检测到登录命令。");
        var vars=Prepare(store,p,dir,login);
        return ConsoleWindow(c.Cli,CodexArgs(c,login,p),dir,vars,"Codex · "+p.Name);
    }
    internal static string CodexArgs(Installation c,bool login,Profile profile=null){
        string auth=profile!=null&&profile.Mode=="chat"?"-c cli_auth_credentials_store=keyring ":"";
        if(login)return auth+"login";
        return auth+(c.Strict?"--strict-config ":"")+(profile!=null&&profile.Workspace?"--sandbox workspace-write --ask-for-approval on-request":"--dangerously-bypass-approvals-and-sandbox");
    }
    internal static int ConsoleWindow(string cli,string args,string cwd,SortedDictionary<string,string> vars,string title,bool hidden=false,ServiceJob job=null,System.IO.Pipes.AnonymousPipeServerStream pipe=null){
        string block=String.Join("\0",vars.Select(x=>x.Key+"="+x.Value))+"\0\0";
        var ptr=Marshal.StringToHGlobalUni(block);
        try{
            var si=new Startup{cb=Marshal.SizeOf(typeof(Startup)),title=title};Handles h;
            if(hidden){si.flags=1;si.show=0;}
            if(pipe!=null){
                si.flags|=0x100;
                si.output=si.error=pipe.ClientSafePipeHandle.DangerousGetHandle();
            }
            if(!CreateProcess(cli,new StringBuilder("\""+cli+"\" "+args),IntPtr.Zero,IntPtr.Zero,pipe!=null,pipe!=null?0x08000404u:job==null?0x410u:0x414u,ptr,cwd,ref si,out h))
                throw new Notice("无法创建控制台窗口。Windows 错误码 "+Marshal.GetLastWin32Error());
            try{
                if(job!=null)job.Attach(h.process,h.thread);
                return (int)h.pid;
            }finally{CloseHandle(h.process);CloseHandle(h.thread);}
        }finally{Marshal.Copy(new byte[block.Length*2],0,ptr,block.Length*2);Marshal.FreeHGlobal(ptr);}
    }
    internal static void Desktop(Installation c){
        if(c.Desktop=="")throw new Notice("未检测到桌面客户端。");
        var env=Platform.Clean("");env.Remove("CODEX_HOME");
        ConsoleWindow(Path.Combine(Environment.SystemDirectory,"explorer.exe"),@"shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!App",Platform.User,env,"Codex");
    }
}
}
