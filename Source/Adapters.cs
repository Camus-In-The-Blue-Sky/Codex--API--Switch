using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CodexSwitch {
internal abstract class ClientAdapter {
    internal Store Store;
    internal Installation Info=new Installation();
    internal Profile Current {get{return Store.Data.Items.First(x=>x.Id==Store.Data.Active);}}
    internal abstract void Detect(string probe);
    internal abstract int Start(string dir,bool login);
    internal void Restore(string file){Store.Undo(file);}
    internal void Save(Profile p,string key){Store.Save(p,key);}
}
internal class CodexAdapter:ClientAdapter {
    internal CodexAdapter(Store s){Store=s;}
    internal override void Detect(string probe){var found=new Installation();found.Detect(probe);Info=found;}
    internal override int Start(string dir,bool login){return Launch.Start(Info,Store,Current,dir,login);}
}
internal partial class AntigravityAdapter:ClientAdapter {
    internal string Settings=Path.Combine(Platform.User,@".gemini\antigravity-cli\settings.json");
    internal bool Session,Model;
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
        if(File.Exists(app))Info.Desktop=System.Diagnostics.FileVersionInfo.GetVersionInfo(app).ProductVersion;
        foreach(string path in list.Distinct(StringComparer.OrdinalIgnoreCase)){
            try{
                if(!File.Exists(path)||!Publisher.Signed(path,true))continue;
                int code;
                string ver=Platform.RunReadOnly(path,"--version",probe,probe,out code).Trim();
                if(code!=0||!Regex.IsMatch(ver,@"^\d+\.\d+\.\d+[-.\w]*$"))continue;
                string h=Platform.RunReadOnly(path,"--help",probe,probe,out code);
                if(code!=0)continue;
                Info.Cli=path;Info.Version=ver;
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
        if(!p.Gemini||p.Window!=0||!Regex.IsMatch(p.Model,@"\A(?:[a-zA-Z0-9][a-zA-Z0-9._-]{0,119})?\z"))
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
        var env=Platform.Clean("");env.Remove("CODEX_HOME");
        if(p.Mode!="chat"){
            env["GEMINI_API_KEY"]=Store.GetKey(p);
            if(p.Mode=="relay")env["GOOGLE_GEMINI_BASE_URL"]=p.Url.TrimEnd('/');
        }
        return env;
    }
    internal override int Start(string dir,bool login){
        var p=Current;
        if(!Session||!Publisher.Signed(Info.Cli,true))throw new Notice("需要带 Google 签名且支持 --settings 和 --no-server 的 agy。");
        if(p.Model!=""&&!Model)throw new Notice("当前版本不支持 --model。");
        var env=Prepare(p,dir,login);
        if(login&&!Info.Login)throw new Notice("当前版本未检测到登录命令。");
        if(!login&&p.Effort!=""&&!Effort)throw new Notice("此版本未检测到 --effort，请使用默认等级。");
        return Launch.ConsoleWindow(Info.Cli,login?"login":Arguments(p),dir,env,"Antigravity · "+p.Name);
    }
}
}
