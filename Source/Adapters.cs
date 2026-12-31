using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CodexSwitch {
internal static class MarketplaceCache {
    // agy owns this cache and can rebuild it from its signed-in marketplace source.
    // Recover only when the existing directory cannot be used for a real write.
    internal static void Ensure(string root,out string recovery){
        recovery="";
        if(String.IsNullOrWhiteSpace(root))throw new Notice("未找到 Antigravity 插件缓存目录。");
        string full=Path.GetFullPath(root).TrimEnd('\\');
        bool existed=Directory.Exists(full);
        try{
            if(File.Exists(full))throw new Notice("Antigravity 插件缓存路径被文件占用，请先处理："+full);
            if(!existed){
                Directory.CreateDirectory(full);
                return;
            }
            if((File.GetAttributes(full)&FileAttributes.ReparsePoint)!=0)
                throw new Notice("Antigravity 插件缓存目录是重解析点，已停止自动修复。请检查："+full);
            bool readOnly=false;
            foreach(string file in Directory.EnumerateFiles(full,"*",SearchOption.AllDirectories)){
                var attributes=File.GetAttributes(file);
                if((attributes&FileAttributes.ReparsePoint)!=0)
                    throw new Notice("Antigravity 插件缓存中包含链接，已停止自动修复。请检查："+file);
                if((attributes&FileAttributes.ReadOnly)!=0){File.SetAttributes(file,attributes&~FileAttributes.ReadOnly);readOnly=true;}
            }
            var state=Check(full);
            if(state==CacheState.Ready){
                if(readOnly)recovery="已清除 Antigravity 插件缓存的只读属性，保留原缓存。";
                return;
            }
            if(state==CacheState.Busy)return;
            string stale=full+".stale-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6);
            Directory.Move(full,stale);
            try{Directory.CreateDirectory(full);}
            catch{try{Directory.Move(stale,full);}catch{}throw;}
            recovery="原 Antigravity 插件缓存不可写，已隔离旧目录；CLI 将重新获取官方市场目录。";
            try{Directory.Delete(stale,true);}catch{/* An open stale handle is harmless; the fresh cache is already usable. */}
        }catch(Notice){throw;}
        catch(Exception){
            throw new Notice("无法准备 Antigravity 插件缓存，请关闭其他占用缓存的 agy 进程并检查目录权限："+full);
        }
    }
    internal static bool TryEnsure(string root,out string recovery,out string error){
        recovery="";error="";
        try{Ensure(root,out recovery);return true;}
        catch(Notice notice){error=notice.Message;return false;}
        catch(Exception){error="无法准备 Antigravity 插件缓存："+root;return false;}
    }
    enum CacheState {Ready,Busy,Unusable}
    static CacheState Check(string root){
        for(int attempt=0;attempt<3;attempt++){
            try{
                foreach(string file in Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)){
                    using(var stream=new FileStream(file,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite|FileShare.Delete)){stream.ReadByte();}
                }
                string probe=Path.Combine(root,".aids-cache-health-"+Guid.NewGuid().ToString("N")+".tmp");
                using(var stream=new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){stream.WriteByte(0);}
                return CacheState.Ready;
            }catch(UnauthorizedAccessException){return CacheState.Unusable;}
            catch(IOException error){
                int code=error.HResult&0xffff;
                if(code!=32&&code!=33)return CacheState.Unusable;
                if(attempt==2)return CacheState.Busy;
                System.Threading.Thread.Sleep(100);
            }
        }
        return CacheState.Busy;
    }
}
internal static class AntigravityPrivateProfile {
    // API-key/relay sessions do not need Google OAuth state. If the shared profile
    // is not writable by this process, give agy a private, writable data root instead
    // of letting its marketplace cache failure prevent the CLI from starting.
    internal static string Create(Store store){
        var candidates=new List<string>();
        try{candidates.Add(Path.Combine(store.Root,"runtime","gemini-home"));}catch{}
        try{candidates.Add(Path.Combine(Path.GetTempPath(),"CodexSwitch","Antigravity2","gemini-home"));}catch{}
        foreach(string candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase)){
            try{
                string full=Path.GetFullPath(candidate).TrimEnd('\\');
                foreach(string dir in new[]{full,Path.Combine(full,"appdata"),Path.Combine(full,"local"),Path.Combine(full,"temp")})Directory.CreateDirectory(dir);
                string probe=Path.Combine(full,".aids-write-"+Guid.NewGuid().ToString("N")+".tmp");
                using(var stream=new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){stream.WriteByte(0);}
                return full;
            }catch{}
        }
        throw new Notice("共享 Antigravity 插件缓存不可写，并且无法创建独立的 API 运行目录。请检查当前进程对应用数据目录或临时目录的写入权限。");
    }
    internal static void Apply(SortedDictionary<string,string> env,string home){
        string root=Path.GetPathRoot(home).TrimEnd('\\');
        env["USERPROFILE"]=home;env["HOME"]=home;
        env["HOMEDRIVE"]=root;env["HOMEPATH"]=home.Substring(root.Length);
        env["APPDATA"]=Path.Combine(home,"appdata");env["LOCALAPPDATA"]=Path.Combine(home,"local");
        env["TEMP"]=Path.Combine(home,"temp");env["TMP"]=env["TEMP"];
    }
}
internal abstract class ClientAdapter {
    internal Store Store;
    internal ClientKind Kind {get{return Store.Agent;}}
    internal string Title {get{return Kind==ClientKind.codex?"Codex":Kind==ClientKind.agy?"Antigravity":"DSH";}}
    internal virtual Features Capabilities {get{return Features.Terminal|Features.Desktop|Features.Models|Features.Account|Features.Reasoning|Features.Paths;}}
    internal string CliPath {get{return Store.Options.Override(Kind);}}
    internal string DesktopPath {get{return Store.Options.Override(Kind,true);}}
    internal virtual void Desktop(string dir,bool isolated){
        if(Kind==ClientKind.codex&&DesktopPath==""){Launch.Desktop(Info);return;}
        string file=Info.DesktopFile;
        if(!File.Exists(file)||!Publisher.Signed(file,Kind))throw new Notice("未检测到签名有效的桌面程序。");
        var env=Platform.Clean("");env.Remove("CODEX_HOME");
        Launch.ConsoleWindow(file,"",dir,env,Title);
    }
    internal Installation Info=new Installation();
    internal Profile Current {get{return Store.Data.Items.First(x=>x.Id==Store.Data.Active);}}
    internal abstract void Detect(string probe);
    internal abstract int Start(string dir,bool login);
    internal void Restore(string file){Store.Undo(file);}
    internal void Save(Profile p,string key){Store.Save(p,key);}
}
internal class CodexAdapter:ClientAdapter {
    internal override Features Capabilities {get{return base.Capabilities|Features.Context|Features.Chat;}}
    internal CodexAdapter(Store s){Store=s;}
    internal override void Detect(string probe){var found=new Installation();found.Detect(probe,CliPath,DesktopPath);Info=found;}
    internal override int Start(string dir,bool login){return Launch.Start(Info,Store,Current,dir,login);}
}
internal partial class AntigravityAdapter:ClientAdapter {
    internal string Settings=Path.Combine(Platform.User,@".gemini\antigravity-cli\settings.json");
    internal string CacheRoot=Path.Combine(Platform.User,@".gemini\antigravity-cli\cache\marketplaces");
    internal string CacheRecovery="";
    internal bool Session,Model,SkipPermissions;
    internal override Features Capabilities {get{return base.Capabilities|Features.Web|Features.Chat;}}
    internal string Access {get{return SkipPermissions?" --dangerously-skip-permissions":"";}}
    internal AntigravityAdapter(Store s){Store=s;}
    internal static Catalog Seed(){
        var c=new Catalog();
        c.Items.Add(new Profile{Gemini=true,Mode="chat",Name="Google 账号"});
        c.Items.Add(new Profile{Gemini=true,Mode="api",Name="Gemini API",Url=Profile.Google});
        c.Active=c.Items[0].Id;return c;
    }
    internal override void Detect(string probe){
        var list=new List<string>{Path.Combine(Platform.Local,@"agy\bin\agy.exe"),Path.Combine(Platform.User,@".local\bin\agy.exe")};
        foreach(string folder in ((Environment.GetEnvironmentVariable("PATH")??"")+";"+Environment.GetEnvironmentVariable("PATH",EnvironmentVariableTarget.User)).Split(';')){
            try{if(Path.IsPathRooted(folder))list.Add(Path.Combine(folder,"agy.exe"));}catch{}
        }
        Info=new Installation();Session=Model=Hub=Effort=Models=false;
        string app=Path.Combine(Platform.Local,@"Programs\antigravity\Antigravity.exe");
        if(CliPath!="")list=new List<string>{CliPath};
        if(DesktopPath!="")app=DesktopPath;
        Info.DesktopFile=app;
        if(File.Exists(app))Info.Desktop=System.Diagnostics.FileVersionInfo.GetVersionInfo(app).ProductVersion;
        foreach(string path in list.Distinct(StringComparer.OrdinalIgnoreCase)){
            try{
                if(!File.Exists(path)||!Publisher.Signed(path,Kind))continue;
                int code;
                string ver=Platform.RunReadOnly(path,"--version",probe,probe,out code).Trim();
                if(code!=0||!Regex.IsMatch(ver,@"^\d+\.\d+\.\d+[-.\w]*$"))continue;
                string h=Platform.RunReadOnly(path,"--help",probe,probe,out code);
                if(code!=0)continue;
                Info.Cli=path;Info.Version=ver;
                SkipPermissions=h.Contains("--dangerously-skip-permissions");
                Session=h.Contains("--settings")&&h.Contains("--no-server");
                Model=h.Contains("--model ");Info.Login=Regex.IsMatch(h,@"(?m)^\s+login\s+");
                Hub=h.Contains("--hub-port")&&h.Contains("--hub ");
                Effort=h.Contains("--effort ");Models=Regex.IsMatch(h,@"(?m)^\s+models\s+");
                Info.Flags=Session?"--settings   --no-server"+(Model?"   --model":""):"不支持会话隔离";
                Info.Flags+=(Hub?"   --hub":"")+(Effort?"   --effort":"");
                break;
            }catch{}
        }
    }
    internal static void Validate(Profile p){
        if(p.Agent!=ClientKind.agy||p.Window!=0||!Regex.IsMatch(p.Model,@"\A(?:[a-zA-Z0-9][a-zA-Z0-9._-]{0,119})?\z"))
            throw new Notice("请填写纯模型 ID，不含网址、斜线或参数，或留空。");
        if(p.Mode=="relay"){
            string path=new Uri(p.Url).AbsolutePath.TrimEnd('/');
            if(Regex.IsMatch(path,@"(?i)/(chat/completions|responses|models|v1beta|generateContent)$"))
                throw new Notice("请填写 Gemini Native 根地址，不能填 Chat Completions、Responses 或版本接口。");
        }
    }
    internal static void InspectSettings(string file,bool account){
        Store.Guard(file);
        if(!File.Exists(file))return;
        try{
            var config=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(file));
            if(config==null)throw new FormatException();
            foreach(var kv in config){
                if(kv.Key.Equals("modelProvider",StringComparison.OrdinalIgnoreCase)&&
                    !new[]{"","gemini"}.Contains(Convert.ToString(kv.Value)))throw new FormatException();
                if(!account&&kv.Key.Equals("customModelsConfig",StringComparison.OrdinalIgnoreCase)&&kv.Value!=null)
                    throw new Notice("共享设置已有自定义模型，可能指向其他地址。已停止 API 启动，未覆盖原设置。");
            }
        }catch(Notice){throw;}catch{throw new Notice("无法安全识别 agy 共享设置，已停止启动。");}
    }
    internal static string Arguments(Profile p,bool list=false){
        p.Check();Validate(p);
        var options=new Dictionary<string,object>();
        bool account=p.Mode=="chat";
        options["modelProvider"]=account?"":"gemini";
        string model=p.Model;
        if(!account&&model!=""&&!ModelList.Variant(model)){
            string id="gemini-api://"+p.Url.Substring(8).TrimEnd('/')+"/models/"+model;
            options["customModelsConfig"]=new {customModels=new Dictionary<string,object>{{model,new {modelName=id,label=model}}}};
        }
        string json=new JavaScriptSerializer().Serialize(options);
        return "--no-server --settings \""+json.Replace("\"","\\\"")+"\""+(list||model==""?"":" --model "+model)+(list||p.Effort==""?"":" --effort "+p.Effort);
    }
    internal SortedDictionary<string,string> Prepare(Profile p,string dir,bool login){
        Store.CheckLaunch(p);Validate(p);
        if(login&&p.Mode!="chat")throw new Notice("仅 Google 账号可登录。");
        if(!Directory.Exists(dir))throw new Notice("请选择有效工作目录。");
        InspectSettings(Settings,p.Mode=="chat");
        string key=p.Mode=="chat"?null:Store.GetKey(p);
        CacheRecovery="";
        var env=NetworkPolicy.EnvironmentFor(Store,p);
        string cacheNote,reason;
        if(MarketplaceCache.TryEnsure(CacheRoot,out cacheNote,out reason))CacheRecovery=cacheNote;
        else if(p.Mode=="chat")throw new Notice(reason);
        else{
            AntigravityPrivateProfile.Apply(env,AntigravityPrivateProfile.Create(Store));
            CacheRecovery="共享插件缓存不可用，已切换到独立运行目录；当前 API Key / 中转站配置继续使用终端，不读写共享会话。";
        }
        if(p.Mode!="chat"){
            env["GEMINI_API_KEY"]=key;
            if(p.Mode=="relay")env["GOOGLE_GEMINI_BASE_URL"]=p.Url.TrimEnd('/');
        }
        return env;
    }
    internal override int Start(string dir,bool login){
        var p=Current;
        if(!Session||!Publisher.Signed(Info.Cli,Kind))throw new Notice("需要带 Google 签名且支持 --settings 和 --no-server 的 agy。");
        if(p.Model!=""&&!Model)throw new Notice("当前版本不支持 --model。");
        var env=Prepare(p,dir,login);
        if(login&&!Info.Login)throw new Notice("当前版本未检测到登录命令。");
        if(!login&&p.Effort!=""&&!Effort)throw new Notice("此版本未检测到 --effort，请使用默认等级。");
        return Launch.ConsoleWindow(Info.Cli,login?"login":Arguments(p)+Access,dir,env,"Antigravity · "+p.Name);
    }
}
}
