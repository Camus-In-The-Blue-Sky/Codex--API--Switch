using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Globalization;

namespace CodexSwitch {
internal class Notice : Exception { public Notice(string s):base(s){} }
public class Profile {
    public string Id, Mode, Name, Url, Model, Effort, Secret;
    public bool Gemini;
    public string Note="";
    public const string Google="https://generativelanguage.googleapis.com";
    public long Window;
    public Profile() { Id=Guid.NewGuid().ToString("N"); Url=Model=Effort=Secret=""; }
    public Profile Copy(){return (Profile)MemberwiseClone();}
    public string Kind {get{return Mode=="chat"?"官方账号":Mode=="api"?"官方 API":"中转站";}}
    public string Variable {get{return "CSW_KEY_"+Id.ToUpperInvariant();}}
    public const string Official="https://api.openai.com/v1";
    public static readonly string[] Levels={"","none","minimal","low","medium","high","xhigh"};
    public static bool ValidId(string id){return id!=null && Regex.IsMatch(id,@"\A[a-f0-9]{32}\z");}
    public static bool Suspicious(string s){
        return Regex.IsMatch(s,@"(?i)(sk[-_]|sess-|eyJ[A-Za-z0-9_-]{5}|bearer |token[=:]|[A-Za-z0-9_]{42,})");
    }
    public static bool ValidUrl(string url){
        Uri u;
        return url!=null && url.Length<=230 && !Suspicious(url) &&
            Regex.IsMatch(url,@"\Ahttps://[a-zA-Z0-9.-]+(:[0-9]{1,5})?(/[a-zA-Z0-9._~-]+)*/?\z") &&
            !url.Contains("/..") && !url.Contains("/./") &&
            Uri.TryCreate(url,UriKind.Absolute,out u) && u.Port>0 && !u.IsLoopback && u.Host.Length>0;
    }
    public void Check(){
        if(!ValidId(Id)||Secret==null||(Secret!=""&&!ValidId(Secret))||
           !(Mode=="chat"||Mode=="api"||Mode=="relay"))throw new Notice("配置标识无效。");
        if(Name==null||!Regex.IsMatch(Name,@"\A[\p{L}\p{Nd} _().·-]{1,32}\z")||Name.Trim()==""||Suspicious(Name))
            throw new Notice("名称请使用 1–32 个中英文字符、数字、空格或短横线。");
        if(Mode=="chat"?(Url!=""||Secret!=""):Mode=="api"?Url!=(Gemini?Google:Official):!ValidUrl(Url))
            throw new Notice("请填写 HTTPS 接口根地址，可带端口和路径，不含密码、参数或片段。");
        if(Model==null||!Regex.IsMatch(Model,@"\A(?:[A-Za-z0-9][a-zA-Z0-9_.:/-]{0,119})?\z")||Suspicious(Model))
            throw new Notice("模型标识仅支持英文字母、数字和 . _ - / :，也可留空。");
        if(Note==null||Note.Length>160||Suspicious(Note)||Regex.IsMatch(Note,@"[\r\n]"))throw new Notice("请检查备注，勿包含敏感信息。");
        if(Gemini)AntigravityAdapter.Validate(this);
        if((Gemini?(!ModelList.Order.Contains(Effort)||(Effort!=""&&Model=="")):!Levels.Contains(Effort))||Window<0||Window>2147483647)
            throw new Notice("请检查推理强度及上下文窗口，留空使用默认值。");
    }
    public string Toml(bool fullAccess=true){
        Check();
        if(Gemini)throw new Notice("Antigravity 不使用 Codex 配置。");
        var b=new StringBuilder();
        b.AppendLine("# Managed by Codex Switch");
        b.AppendLine("project_root_markers = []");
        if(fullAccess){
            b.AppendLine("approval_policy = \"never\"");
            b.AppendLine("sandbox_mode = \"danger-full-access\"");
        }
        if(Model!="")b.AppendLine("model = \""+Model+"\"");
        if(Effort!="")b.AppendLine("model_reasoning_effort = \""+Effort+"\"");
        if(Window>0)b.AppendLine("model_context_window = "+Window.ToString(CultureInfo.InvariantCulture));
        if(Mode=="chat"){
            b.AppendLine("model_provider = \"openai\"");
            b.AppendLine("forced_login_method = \"chatgpt\"");
            b.AppendLine("cli_auth_credentials_store = \"file\"");
        } else {
            b.AppendLine("cli_auth_credentials_store = \"ephemeral\"");
            b.AppendLine("model_provider = \"csw_"+Id+"\"");
            b.AppendLine("[model_providers.csw_"+Id+"]");
            b.AppendLine("name = \""+(Mode=="api"?"OpenAI API":Name)+"\"");
            b.AppendLine("base_url = \""+Url+"\"");
            b.AppendLine("env_key = \""+Variable+"\"");
            b.AppendLine("requires_openai_auth = false");
            b.AppendLine("wire_api = \"responses\"");
        }
        b.AppendLine("[shell_environment_policy]");
        b.AppendLine("exclude = [\"CSW_KEY_*\", \"OPENAI_*\", \"CODEX_API_KEY\", \"CODEX_ACCESS_TOKEN\"]");
        return b.ToString();
    }
}
public class Catalog {
    public List<Profile> Items=new List<Profile>();
    public string Active;
    public bool Dark;
    public void Check(){
        if(Items==null||Items.Count<2||Items.Any(p=>p==null))throw new Notice("目录损坏。");
        foreach(var p in Items)p.Check();
        if(Items.Select(p=>p.Id).Distinct().Count()!=Items.Count||
           Items.Select(p=>p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Items.Count||
           Items.Count(p=>p.Mode=="chat")!=1||Items.Count(p=>p.Mode=="api")!=1||!Items.Any(p=>p.Id==Active))
            throw new Notice("名称重复或配置目录无效。");
    }
}
internal class MachineConfig {
    internal string Home, Source, Provider="未知", Model="", Effort="", RelayUrl="";
    internal long Window;
    internal bool HasConfig;
    internal static MachineConfig Inspect(string dir){
        var m=new MachineConfig{Home=dir,Source=Path.Combine(dir,"config.toml")};
        m.HasConfig=File.Exists(m.Source);
        if(!m.HasConfig||new FileInfo(m.Source).Length>2097152)return m;
        // Only recognize simple, single-line values. Never import auth sections or execute commands.
        string section="";
        foreach(string line in File.ReadLines(m.Source,Encoding.UTF8)){
            var s=line.Trim();
            if(s.StartsWith("[")){section=s.Split('#')[0].Trim().ToLowerInvariant();continue;}
            var a=Regex.Match(s,@"^(model_provider|model|model_reasoning_effort|model_context_window|base_url)\s*=\s*(?:[""']([^""']+)[""']|([0-9_]+))\s*(?:#.*)?$");
            if(!a.Success)continue;
            string k=a.Groups[1].Value, v=a.Groups[2].Value;
            if(section=="[model_providers.aizex]"&&k=="base_url"&&Profile.ValidUrl(v) &&
                Regex.IsMatch(v,@"^https://[a-zA-Z0-9.-]+(:\d+)?(/v[0-9]+)?/?$"))m.RelayUrl=v;
            if(section!="")continue;
            if(k=="model_provider"&&Regex.IsMatch(v,@"^[a-zA-Z0-9_-]{1,30}$")&&!Profile.Suspicious(v))m.Provider=v;
            if(k=="model"&&Regex.IsMatch(v,@"^[a-zA-Z0-9][a-zA-Z0-9._:/-]{0,119}$")&&!Profile.Suspicious(v))m.Model=v;
            if(k=="model_reasoning_effort"&&Profile.Levels.Contains(v))m.Effort=v;
            if(k=="model_context_window")long.TryParse(a.Groups[3].Value.Replace("_",""),out m.Window);
        }
        if(m.Window>int.MaxValue)m.Window=0;
        return m;
    }
    internal Catalog Seed(){
        var c=new Catalog();
        c.Items.Add(new Profile{Mode="chat",Name="ChatGPT"});
        c.Items.Add(new Profile{Mode="api",Name="OpenAI API",Url=Profile.Official});
        if(RelayUrl!="")c.Items.Add(new Profile{Mode="relay",Name="Aizex",Url=RelayUrl,Model=Model,Effort=Effort,Window=Window});
        c.Active=(Provider.ToLowerInvariant()=="aizex"&&RelayUrl!=""?c.Items.Last():c.Items.First()).Id;
        return c;
    }
}
internal class Store {
    internal readonly string Root;
    internal Catalog Data;
    internal static readonly UTF8Encoding Utf=new UTF8Encoding(false,true);
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
    internal string Index {get{return Path.Combine(Root,"catalog.dat");}}
    string Journal {get{return Path.Combine(Root,"pending.dat");}}
    internal string Home(Profile p){if(!Profile.ValidId(p.Id))throw new Notice("目录标识无效。");return Path.Combine(Root,"homes",p.Id);}
    internal string Config(Profile p){return Path.Combine(Home(p),"config.toml");}
    string KeyPath(Profile p){return Path.Combine(Root,"vault",p.Secret+".bin");}
    string Snapshots {get{return Path.Combine(Root,"snapshots");}}
    internal string[] Backups(){return Directory.GetFiles(Snapshots,"*.dat").OrderByDescending(x=>x).ToArray();}
    internal static void Guard(string path){
        if((Directory.Exists(path)||File.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new Notice("发现重解析点，已停止访问隔离目录。");
    }
    internal static void Make(string path){Guard(path);Directory.CreateDirectory(path);Guard(path);}
    internal static void Atomic(string target, byte[] bytes){
        Guard(target);
        var temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}
            if(File.Exists(target)){
                try{File.Replace(temp,target,null);}
                catch(UnauthorizedAccessException){
                    // Low-integrity/restricted launch folders can deny ReplaceFile while
                    // still allowing overwrite. Keep normal atomic replace when available.
                    File.Copy(temp,target,true);File.Delete(temp);
                }
            }else File.Move(temp,target);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static byte[] Protect(byte[] b,string purpose){return ProtectedData.Protect(b,Utf.GetBytes("CodexSwitch/1/"+purpose),DataProtectionScope.CurrentUser);}
    static byte[] Reveal(byte[] b,string purpose){return ProtectedData.Unprotect(b,Utf.GetBytes("CodexSwitch/1/"+purpose),DataProtectionScope.CurrentUser);}
    static byte[] Encode(Catalog c){c.Check();return Protect(Utf.GetBytes(Json.Serialize(c)),"catalog");}
    static Catalog Read(string path){
        Guard(path);
        var c=Json.Deserialize<Catalog>(Utf.GetString(Reveal(File.ReadAllBytes(path),"catalog")));
        c.Check();return c;
    }
    internal readonly bool Gemini;
    internal Store(string root, MachineConfig orig,bool google=false){
        Gemini=google;
        Root=Path.GetFullPath(root);
        string from=Path.GetFullPath(orig.Home).TrimEnd('\\')+"\\",dest=Root.TrimEnd('\\')+"\\";
        if(from.StartsWith(dest,StringComparison.OrdinalIgnoreCase)||dest.StartsWith(from,StringComparison.OrdinalIgnoreCase))
            throw new Notice("原环境与托管目录重叠，请从普通 Windows 桌面启动。");
        Make(Root);Make(Path.Combine(root,"homes"));Make(Path.Combine(root,"vault"));Make(Snapshots);
        if(File.Exists(Journal)){var pending=Read(Journal);Apply(pending,File.Exists(Index)?Read(Index):null);}
        if(File.Exists(Index))Data=Read(Index);
        else Commit(Gemini?AntigravityAdapter.Seed():orig.Seed());
        if(Data.Items.Any(x=>x.Gemini!=Gemini))throw new Notice("客户端目录不匹配。");
    }
    internal Catalog Clone(){return Json.Deserialize<Catalog>(Json.Serialize(Data));}
    static string Purpose(Profile p){return (p.Gemini?"agy|":"")+p.Id+"|"+p.Mode+"|"+p.Url+"|"+p.Secret;}
    internal bool HasKey(Profile p){return p.Secret!=""&&File.Exists(KeyPath(p));}
    internal string GetKey(Profile p){
        p.Check();if(p.Gemini!=Gemini)throw new Notice("密钥与客户端不匹配。");
        if(!HasKey(p))throw new Notice("请先为此供应商单独保存 API Key。");
        Guard(KeyPath(p));
        var b=Reveal(File.ReadAllBytes(KeyPath(p)),Purpose(p));
        try{return Utf.GetString(b);}finally{Array.Clear(b,0,b.Length);}
    }
    internal void Save(Profile p,string input){
        if(p.Gemini!=Gemini)throw new Notice("请为对应客户端单独添加供应商。");
        if(p.Mode=="relay"&&(input.StartsWith("AIza")||input.StartsWith("sk-proj-")||input.StartsWith("sk-svcacct-")))
            throw new Notice("疑似官方密钥，禁止保存到中转站。");
        p.Check();
        var c=Clone();int at=c.Items.FindIndex(x=>x.Id==p.Id);
        if(at>=0){
            var old=c.Items[at];
            if(old.Mode!=p.Mode)throw new Notice("不能改变认证方式。");
            p.Secret=old.Secret;
            if(old.Url!=p.Url&&p.Secret!=""&&input=="")throw new Notice("更改地址需要重新提供专用密钥，也可以新建中转站。");
            c.Items[at]=p;
        }else{p.Secret="";c.Items.Add(p);c.Active=p.Id;}
        c.Check();
        if(input!=""){
            if(p.Mode=="chat"||!Regex.IsMatch(input,@"\A[!-~]{1,4096}\z")||p.Url.Contains(input)||p.Name.Contains(input)||p.Model.Contains(input)||p.Note.Contains(input))
                throw new Notice("密钥格式异常，或其他字段包含密钥。请检查输入。");
            p.Secret=Guid.NewGuid().ToString("N");
            byte[] bytes=Utf.GetBytes(input);
            try{Atomic(KeyPath(p),Protect(bytes,Purpose(p)));}finally{Array.Clear(bytes,0,bytes.Length);}
        }
        Commit(c);
    }
    internal void Select(string id){var c=Clone();c.Active=id;Commit(c);}
    internal void SetTheme(bool dark){var c=Clone();c.Dark=dark;Commit(c);}
    internal void RemoveRelay(string id){
        var c=Clone();var p=c.Items.Single(x=>x.Id==id);
        if(p.Mode!="relay")throw new Notice("内置项不可移除。");
        c.Items.Remove(p);if(c.Active==id)c.Active=c.Items.First(x=>x.Mode=="chat").Id;
        Commit(c);
    }
    internal void Undo(string path){
        if(!Backups().Contains(path))throw new Notice("备份不存在。");
        Commit(Read(path));
    }
    // Only non-routing sections generated by the CLI may follow our canonical prefix.
    static bool TrustTail(string s){
        string part="";
        foreach(var l in s.Split('\n')){
            var t=l.Trim();
            if(t=="")continue;
            if(Regex.IsMatch(t,@"^\[projects\.(?:'[^'\r\n]+'|""(?:[^""\\]|\\.)+"")\]$")){part="projects";continue;}
            if(t=="[tui]"||t=="[windows]"||t=="[notice]"||t=="[features]"){part=t;continue;}
            if(part=="projects"&&Regex.IsMatch(t,@"^trust_level\s*=\s*[""'](untrusted|trusted)[""']$"))continue;
            if(part=="[tui]"&&Regex.IsMatch(t,@"^(screen_reader_detection_done|screen_reader|notifications|animations|show_tooltips)\s*=\s*(true|false)$"))continue;
            if(part=="[windows]"&&Regex.IsMatch(t,@"^sandbox\s*=\s*[""'](elevated|unelevated)[""']$"))continue;
            if(part=="[features]"&&Regex.IsMatch(t,@"^prefer_mxc\s*=\s*(true|false)$"))continue;
            if(part=="[notice]"&&Regex.IsMatch(t,@"^hide_[a-z0-9_]+\s*=\s*(true|false)$"))continue;
            return false;
        }return true;
    }
    internal string Verify(Profile p,Profile other){
        Guard(Path.Combine(Root,"homes"));Guard(Home(p));Guard(Config(p));
        if(!File.Exists(Config(p)))return "";
        string t=File.ReadAllText(Config(p),Utf);
            foreach(var a in new[]{p,other})if(a!=null){
                var norm=t.Replace("\r\n","\n");
                foreach(string candidate in new[]{a.Toml().Replace("\r\n","\n"),a.Toml(false).Replace("\r\n","\n")}){
                    if(norm.StartsWith(candidate,StringComparison.Ordinal)&&TrustTail(norm.Substring(candidate.Length)))return norm.Substring(candidate.Length);
                }
            }
        throw new Notice("托管的 config.toml 已被外部更改。为保护数据，已停止覆盖和启动。请将该文件移出隔离目录再重试。");
    }
    void Commit(Catalog c){
        c.Check();
        if(c.Items.Any(x=>x.Gemini!=Gemini))throw new Notice("快照所属客户端不符。");
        if(File.Exists(Journal))throw new Notice("上次写入未完成，请重启管理器以继续恢复。");
        if(!Gemini)foreach(var p in c.Items){
            var old=Data==null?null:Data.Items.FirstOrDefault(x=>x.Id==p.Id);
            if(old==null||old.Toml()!=p.Toml())Verify(old??p,null);
        }
        if(Data!=null){
            var stamp=DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff",CultureInfo.InvariantCulture);
            Atomic(Path.Combine(Snapshots,stamp+"-"+Guid.NewGuid().ToString("N").Substring(0,6)+".dat"),Encode(Data));
        }
        Atomic(Journal,Encode(c));Apply(c,Data);
    }
    void Apply(Catalog next,Catalog old){
        if(next.Items.Any(x=>x.Gemini!=Gemini))throw new Notice("待恢复数据所属客户端不符。");
        if(!Gemini)foreach(var p in next.Items){
            var prior=old==null?null:old.Items.FirstOrDefault(x=>x.Id==p.Id);
            if(prior!=null&&prior.Toml()==p.Toml()&&File.Exists(Config(p)))continue;
            string tail=Verify(p,prior);
            Make(Home(p));
            if(File.Exists(Config(p))){
                string stamp=DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff",CultureInfo.InvariantCulture);
                Atomic(Path.Combine(Snapshots,stamp+"-"+p.Id+".toml.dpapi"),
                    Protect(File.ReadAllBytes(Config(p)),"config/"+p.Id));
            }
            Atomic(Config(p),Utf.GetBytes(p.Toml()+tail));
        }
        Atomic(Index,Encode(next));Data=next;File.Delete(Journal);
    }
    internal void CheckLaunch(Profile p){
        if(File.Exists(Journal))throw new Notice("上次写入未完成，请重启管理器。");
        if(p.Gemini!=Gemini)throw new Notice("客户端不匹配。");
        if(Gemini){p.Check();return;}
        Verify(p,null);
        if(!File.Exists(Config(p)))throw new Notice("托管配置缺失，请重新保存。");
        string auth=Path.Combine(Home(p),"auth.json");Guard(auth);
        if(p.Mode!="chat"&&File.Exists(auth))throw new Notice("API 隔离目录中发现额外认证文件，已阻止启动。");
    }
}
}
