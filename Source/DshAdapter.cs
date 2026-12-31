using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Reflection;
using Microsoft.Win32;

namespace CodexSwitch {
internal sealed class DshAdapter:ClientAdapter {
    internal const string Official="https://api.deepseek.com";
    const string Binary="DeepSeek Harness.exe";
    const string Script=@"resources\app.asar\dsh\node_modules\@deepseek-ai\dsh-desktop-host\lib\cli.js";
    internal static readonly string[] Protocols={"openai-completions","openai-responses","anthropic-messages"};
    internal static readonly string[] Efforts={"","off","minimal","low","medium","high","xhigh","max"};
    internal string Defaults="未检测到桌面设置";
    internal bool Signed;
    internal override Features Capabilities {get{return base.Capabilities|Features.Web;}}
    internal DshAdapter(Store store){Store=store;}
    internal static Catalog Seed(){
        var c=new Catalog();
        c.Items.Add(new Profile{Agent=ClientKind.dsh,Name="DeepSeek 官方账号",Mode="chat",Provider="deepseek-account",Model="deepseek-flash"});
        c.Items.Add(new Profile{Agent=ClientKind.dsh,Name="DeepSeek 官方 API",Mode="api",Provider="deepseek-official",Model="deepseek-flash",Url=Official});
        c.Active=c.Items[0].Id;return c;
    }
    internal static void Validate(Profile p){
        if(p.Agent!=ClientKind.dsh||p.Window!=0||!Efforts.Contains(p.Effort)||!Protocols.Contains(p.Protocol)||p.Model=="")
            throw new Notice("请填写 DSH 模型 ID 并检查协议和推理等级。");
        if(String.IsNullOrEmpty(p.Provider)||!Regex.IsMatch(p.Provider,@"\A[a-z][a-z0-9_.-]{0,47}\z")||Profile.Suspicious(p.Provider)||
            (p.Mode=="chat"?p.Provider!="deepseek-account":p.Mode=="api"?p.Provider!="deepseek-official":
            new[]{"deepseek-account","deepseek-official","constructor","prototype"}.Contains(p.Provider)))
            throw new Notice("请使用独立 Provider ID，以小写字母开头，可含数字、点、横线和下划线。");
    }
    internal static string Patch(Profile p){
        p.Check();Validate(p);
        var b=new StringBuilder("- id: agent-default-model\n  config:\n");
        b.AppendLine("    provider: '"+p.Provider+"'").AppendLine("    model: '"+p.Model+"'");
        if(p.Effort!="")b.AppendLine("    reasoningEffort: '"+p.Effort+"'");
        if(p.Mode=="relay"){
            b.AppendLine("- id: llm-pi-ai\n  config:\n    providers:");
            b.AppendLine("      '"+p.Provider+"':");
            b.AppendLine("        api: '"+p.Protocol+"'");
            b.AppendLine("        baseURL: '"+p.Url.TrimEnd('/')+"'");
            b.AppendLine("        apiKeyEnv: '"+p.Variable+"'");
            b.AppendLine("        models:\n          - id: '"+p.Model+"'");
            if(p.Effort!=""&&p.Effort!="off")b.AppendLine("            reasoningEfforts:\n              "+p.Effort+": '"+p.Effort+"'");
        }
        return b.ToString();
    }
    static IEnumerable<string> Candidates(){
        var paths=new List<string>{@"E:\DSH\DeepSeek Harness.exe"};
        foreach(string root in new[]{Platform.Local+@"\Programs",Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)}){
            foreach(string name in new[]{"DeepSeek Harness","DSH","deepseek-harness"})paths.Add(Path.Combine(root,name,Binary));
        }
        foreach(var scope in new[]{EnvironmentVariableTarget.Process,EnvironmentVariableTarget.User}){
            foreach(string dir in (Environment.GetEnvironmentVariable("PATH",scope)??"").Split(';')){
                try{
                    string path=dir.Trim(' ','"');
                    if(!Path.IsPathRooted(path))continue;
                    if(File.Exists(Path.Combine(path,"dsh.cmd")))paths.Add(Resolve(Path.Combine(path,"dsh.cmd")));
                    paths.Add(Path.Combine(path,Binary));
                }catch{}
            }
        }
        foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine})
        foreach(string branch in new[]{@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"}){
            try{
                using(var key=hive.OpenSubKey(branch))foreach(string sub in key.GetSubKeyNames()){
                    using(var entry=key.OpenSubKey(sub)){
                        if(entry==null||!Convert.ToString(entry.GetValue("DisplayName")).StartsWith("DeepSeek Harness",StringComparison.OrdinalIgnoreCase))continue;
                        string folder=entry.GetValue("InstallLocation") as string;
                        if(!String.IsNullOrEmpty(folder))paths.Add(Path.Combine(folder.Trim('"'),Binary));
                        paths.Add(Convert.ToString(entry.GetValue("DisplayIcon")).Split(',')[0].Trim('"'));
                    }
                }
            }catch{}
        }
        foreach(var path in paths)if(!String.IsNullOrEmpty(path))yield return path;
        foreach(var folder in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory,Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms}){
            string[] files;
            try{files=Directory.GetFiles(Environment.GetFolderPath(folder),"*DeepSeek*.lnk",SearchOption.AllDirectories);}catch{continue;}
            foreach(string file in files){
                string path;
                try{
                    var shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                    object lnk=shell.GetType().InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{file});
                    path=(string)lnk.GetType().InvokeMember("TargetPath",BindingFlags.GetProperty,null,lnk,null);
                }catch{continue;}
                yield return path;
            }
        }
    }
    internal static string Resolve(string file){
        if(Path.GetFileName(file).Equals("dsh.cmd",StringComparison.OrdinalIgnoreCase))
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file),@"..\..\..\..",Binary));
        return file;
    }
    internal void Inspect(){
        string root=Path.Combine(Platform.User,@".dsh\profiles\desktop");
        try{
            string patch=Path.Combine(root,"cordis.patch.yml"),package=Path.Combine(root,"package.json");
            Store.Guard(root);Store.Guard(patch);Store.Guard(package);
            var values=new List<string>();bool reading=false;
            if(File.Exists(patch))foreach(var line in File.ReadLines(patch)){
                if(line.StartsWith("-"))reading=line.Trim()=="- id: agent-default-model";
                var m=Regex.Match(line,@"^\s+(?:provider|model|reasoningEffort):\s+['""]?([a-zA-Z0-9./_-]{1,80})['""]?\s*$");
                if(reading&&m.Success&&!Profile.Suspicious(m.Groups[1].Value))values.Add(m.Groups[1].Value);
            }
            if(File.Exists(package)){
                var metadata=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(package));
                object raw;
                if(metadata.TryGetValue("dependencies",out raw))values.AddRange(((Dictionary<string,object>)raw).Keys.Where(n=>Regex.IsMatch(n,@"^[@a-zA-Z0-9./_-]+$")&&!Profile.Suspicious(n)));
            }
            if(values.Count>0)Defaults=String.Join("  /  ",values);
        }catch{}
    }
    static string ScriptArgs(string file,string args){
        return "--expose-internals \""+Path.Combine(Path.GetDirectoryName(file),Script)+"\" "+args;
    }
    internal static string Probe(string file,string root,string args,out int code){
        var env=Platform.Clean("");env.Remove("CODEX_HOME");
        env["DSH_HOME"]=root;env["ELECTRON_RUN_AS_NODE"]="1";
        return Platform.RunReadOnly(file,ScriptArgs(file,args),root,root,out code,env);
    }
    internal override void Detect(string probe){
        Inspect();
        var result=new Installation();Signed=false;
        foreach(string path in (CliPath==""?Candidates():new[]{Resolve(CliPath)}).Distinct(StringComparer.OrdinalIgnoreCase)){
            try{
                if(!File.Exists(path))continue;
                bool signed=Publisher.Signed(path,Kind);
                if(!signed&&CliPath=="")continue;
                int code;
                string ver=Probe(path,probe,"--version",out code).Trim();
                if(code!=0||!Regex.IsMatch(ver,@"^\d+\.\d+\.\d+[-.\w]*$"))continue;
                string help=Probe(path,probe,"--help",out code);
                if(code!=0||!help.Contains("--patch")||!help.Contains("--dump-config"))continue;
                result.Cli=path;result.Version=ver;result.Desktop=ver;
                result.Flags=(signed?"DeepSeek 签名有效":"用户确认的自定义路径")+"   ·   --profile   --patch   --dump-config";
                Signed=signed;break;
            }catch{}
        }
        result.DesktopFile=DesktopPath==""?result.Cli:DesktopPath;
        Info=result;
    }
    void CheckBinary(){
        if(!File.Exists(Info.Cli)||(!Publisher.Signed(Info.Cli,Kind)&&(CliPath==""||Resolve(CliPath)!=Info.Cli||Signed)))
            throw new Notice("未检测到可用的 DeepSeek Harness，请检查安装路径和签名。");
    }
    internal SortedDictionary<string,string> Prepare(Profile p){
        Store.CheckLaunch(p);Validate(p);
        string home=Store.Home(p);
        Store.Guard(Path.Combine(Store.Root,"homes"));Store.Make(home);
        var vars=NetworkPolicy.EnvironmentFor(Store,p);
        vars["DSH_HOME"]=home;vars["DSH_PERMISSION_MODE"]="danger-full-access";
        if(p.Mode!="chat")vars[p.Variable]=Store.GetKey(p);
        byte[] bytes=Store.Utf.GetBytes(Patch(p));
        string overlay;
        // Existing terminals must keep their original route even after an endpoint edit.
        using(var sha=System.Security.Cryptography.SHA256.Create()){
            string tag=BitConverter.ToString(sha.ComputeHash(bytes),0,10).Replace("-","");
            overlay=Path.Combine(home,"switch-"+tag+".yml");
        }
        Store.Atomic(overlay,bytes);
        vars["CSW_DSH_PATCH"]=overlay;
        if(Info.Cli!="")vars["PATH"]=Path.Combine(Path.GetDirectoryName(Info.Cli),@"resources\runtime\cli\bin")+";"+vars["PATH"];
        return vars;
    }
    internal ProcessStartInfo Web(Profile p,string dir,int port){
        CheckBinary();
        if(port<1||port>65535)throw new Notice("端口超出范围。");
        var env=Prepare(p);env["ELECTRON_RUN_AS_NODE"]="1";
        string args="--profile web --patch \""+env["CSW_DSH_PATCH"]+"\" --host 127.0.0.1 --port "+port+" --no-open";
        var si=new ProcessStartInfo(Info.Cli,ScriptArgs(Info.Cli,args)){UseShellExecute=false,WorkingDirectory=dir};
        si.EnvironmentVariables.Clear();foreach(var kv in env)si.EnvironmentVariables[kv.Key]=kv.Value;
        return si;
    }
    internal static string Extract(string text,int port){
        var m=Regex.Match(Regex.Replace(text,@"\x1B\[[0-9;?]*[A-Za-z]",""),@"http://(?:localhost|127\.0\.0\.1):"+port+@"/?(?:\?token=[a-zA-Z0-9_~.%+=/-]{8,2048})?(?=\s|$)");
        return m.Success?m.Value:null;
    }
    internal override int Start(string dir,bool login){
        CheckBinary();var vars=Prepare(Current);
        vars["CSW_DSH_EXE"]=Info.Cli;vars["CSW_DSH_CLI"]=Path.Combine(Path.GetDirectoryName(Info.Cli),Script);
        string command=@"function global:dsh {
            $env:ELECTRON_RUN_AS_NODE='1'
            try { & $env:CSW_DSH_EXE --expose-internals $env:CSW_DSH_CLI --patch $env:CSW_DSH_PATCH @args }
            finally { Remove-Item Env:ELECTRON_RUN_AS_NODE -ErrorAction SilentlyContinue }
        }
        Write-Host 'DSH  |  隔离环境，已加载供应商补丁。示例  dsh --profile headless  或  dsh --profile tui' ";
        return Launch.ConsoleWindow(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -NoExit -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(command)),dir,vars,"DSH · "+Current.Name);
    }
    internal override void Desktop(string dir,bool isolated){
        string path=Info.DesktopFile;
        if(!File.Exists(path)||(!Publisher.Signed(path,Kind)&&DesktopPath!=path))throw new Notice("请检查桌面程序安装或确认自定义路径。");
        var env=Platform.Clean("");env.Remove("CODEX_HOME");
        NetworkPolicy.Apply(env,Store.Options,Current);
        if(isolated){Store.Guard(Path.Combine(Store.Root,"homes"));Store.Make(Store.Home(Current));env["DSH_HOME"]=Store.Home(Current);env["DSH_PERMISSION_MODE"]="danger-full-access";}
        Launch.ConsoleWindow(path,"",dir,env,"DeepSeek Harness");
    }
}
}