using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace CodexSwitch {
internal enum ClientKind {codex,agy,dsh}
[Flags] internal enum Features {Terminal=1, Web=2, Desktop=4, Models=8, Reasoning=16, Context=32, Account=64, Paths=128, Chat=256}
internal class Preferences {
    public string Proxy="direct", ProxyUrl="";
    public Dictionary<string,string> Paths=new Dictionary<string,string>();
    public List<string> Recent=new List<string>(),Pinned=new List<string>();
    public List<string> LaunchSet=new List<string>{"Codex","Antigravity"};
    public int WebPort=4500, HubPort=4400;
    internal string Override(ClientKind kind,bool desktop=false){
        string s;
        return Paths.TryGetValue(kind+(desktop?".desktop":".cli"),out s)?s:"";
    }
    internal void Visit(string path){
        Recent.RemoveAll(x=>String.Equals(x,path,StringComparison.OrdinalIgnoreCase));
        Recent.Insert(0,path);Recent=Recent.Take(10).ToList();
    }
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
    internal static Preferences Read(string root){
        string path=Path.Combine(root,"preferences.dat");
        if(!File.Exists(path))return new Preferences();
        Store.Guard(path);
        var settings=Json.Deserialize<Preferences>(Store.Utf.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser)));
        NetworkPolicy.Validate(settings.Proxy,settings.ProxyUrl,false);
        return settings;
    }
    internal void Save(string root){
        NetworkPolicy.Validate(Proxy,ProxyUrl,false);
        Store.Atomic(Path.Combine(root,"preferences.dat"),ProtectedData.Protect(Store.Utf.GetBytes(Json.Serialize(this)),null,DataProtectionScope.CurrentUser));
    }
}
internal static class Transfer {
    // Deliberately exclude notes, paths, proxy URLs, identifiers and vault references.
    internal static string Export(Profile p){
        p.Check();
        return new JavaScriptSerializer().Serialize(new {p.Client,p.Mode,p.Name,p.Url,p.Model,p.Effort,p.Window,p.Workspace,p.Provider,p.Protocol});
    }
    internal static Profile Import(string json,ClientKind kind){
        if(json.Length>16384)throw new Notice("文件过大。");
        var j=new JavaScriptSerializer();
        var map=j.Deserialize<Dictionary<string,object>>(json);
        if(map.Keys.Except(new[]{"Client","Mode","Name","Url","Model","Effort","Window","Workspace","Provider","Protocol"}).Any())
            throw new Notice("包含不支持的字段，请使用本工具导出的脱敏 JSON。");
        var p=j.Deserialize<Profile>(json);
        p.Check();
        if(p.Agent!=kind)throw new Notice("请先切换到对应 Agent。");
        return p;
    }
}
}