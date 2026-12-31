using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CodexSwitch {
internal static class NetworkPolicy {
    internal static readonly string[] Modes={"direct","inherit","custom"};
    internal static readonly string[] Names={"直连","继承代理","自定义代理"};
    static readonly string[] Variables={"HTTP_PROXY","HTTPS_PROXY","ALL_PROXY","NO_PROXY","SSL_CERT_FILE","NODE_EXTRA_CA_CERTS"};
    internal static void Validate(string mode,string url,bool perProfile){
        if((!Modes.Contains(mode)&&!(perProfile&&mode==""))||url==null)throw new Notice("代理模式无效。");
        if(mode!="custom"){if(url!="")throw new Notice("请清空代理地址。");return;}
        Uri u;
        if(!Uri.TryCreate(url,UriKind.Absolute,out u)||!Regex.IsMatch(url,@"^https?://[A-Za-z0-9.\[\]:-]+/?\z")||u.Port<1||Profile.Suspicious(url))
            throw new Notice("请填写无凭据的代理地址，例如 http://127.0.0.1:7890");
    }
    internal static SortedDictionary<string,string> EnvironmentFor(Store store,Profile p){
        var env=Platform.Clean(store.Home(p));
        if(p.Agent!=ClientKind.codex)env.Remove("CODEX_HOME");
        Apply(env,store.Options,p);
        return env;
    }
    internal static void Apply(IDictionary<string,string> env,Preferences defaults,Profile p){
        string mode=p.Proxy==""?defaults.Proxy:p.Proxy,url=p.Proxy==""?defaults.ProxyUrl:p.ProxyUrl;
        Validate(mode,url,false);
        foreach(string name in Variables){
            env.Remove(name);
            if(mode=="direct")continue;
            string value=Environment.GetEnvironmentVariable(name)??Environment.GetEnvironmentVariable(name,EnvironmentVariableTarget.User);
            if(mode=="custom"&&name.EndsWith("_PROXY")&&name!="NO_PROXY")value=url;
            if(!String.IsNullOrEmpty(value))env[name]=value;
        }
    }
    internal static IWebProxy Proxy(Store store,Profile p,Uri dest){
        var env=EnvironmentFor(store,p);
        string bypass,url;
        if(env.TryGetValue("NO_PROXY",out bypass)){
            foreach(string value in bypass.Split(',')){
                string domain=value.Trim().TrimStart('.');
                if(domain=="*"||dest.Host.Equals(domain,StringComparison.OrdinalIgnoreCase)||dest.Host.EndsWith("."+domain,StringComparison.OrdinalIgnoreCase))return null;
            }
        }
        if(!env.TryGetValue("HTTPS_PROXY",out url)&&!env.TryGetValue("ALL_PROXY",out url))return null;
        if(!url.StartsWith("http://",StringComparison.OrdinalIgnoreCase))throw new Notice("本机 .NET 探测只支持 HTTP 代理。");
        return new WebProxy(url);
    }
}
internal class Endpoint {
    internal string Summary;
    internal int Code;
    internal string[] Models=new string[0];
    internal static string[] Parse(string json,string secret){
        var j=new JavaScriptSerializer{MaxJsonLength=4194304};
        var root=j.DeserializeObject(json) as Dictionary<string,object>;
        object rows;
        if(root==null||(!root.TryGetValue("data",out rows)&&!root.TryGetValue("models",out rows))||!(rows is object[]))return new string[0];
        var ids=new List<string>();
        foreach(var row in ((object[])rows).OfType<Dictionary<string,object>>()){
            object id;
            if(!row.TryGetValue("slug",out id)&&!row.TryGetValue("id",out id)&&!row.TryGetValue("name",out id))continue;
            string s=Regex.Replace(Convert.ToString(id),@"^models/","");
            if(Regex.IsMatch(s,@"\A[a-zA-Z0-9][\w.:/-]{0,119}\z")&&!Profile.Suspicious(s)&&!s.StartsWith("AIza")&&(secret==""||!s.Contains(secret)))ids.Add(s);
        }
        return ids.Distinct().Take(500).ToArray();
    }
    internal static Endpoint Get(Store store,Profile p,bool models){
        p.Check();
        if(p.Mode=="chat")throw new Notice("账号模式由客户端授权，无法用 API Key 测试。");
        string secret=store.GetKey(p);
        bool google=p.Agent==ClientKind.agy;
        var dest=new Uri(p.Url.TrimEnd('/')+(google?"/v1beta/models":"/models"));
        var req=(HttpWebRequest)WebRequest.Create(dest);
        req.Proxy=NetworkPolicy.Proxy(store,p,dest);
        req.Method="GET";req.AllowAutoRedirect=false;req.Timeout=9000;req.ReadWriteTimeout=6000;
        req.KeepAlive=false;req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        if(google)req.Headers["x-goog-api-key"]=secret;
        else if(p.Agent==ClientKind.dsh&&p.Mode=="relay"&&p.Protocol=="anthropic-messages"){
            req.Headers["x-api-key"]=secret;req.Headers["anthropic-version"]="2023-06-01";
        }else req.Headers[HttpRequestHeader.Authorization]="Bearer "+secret;
        var timer=Stopwatch.StartNew();
        HttpWebResponse res=null;
        try{
            try{res=(HttpWebResponse)req.GetResponse();}
            catch(WebException error){
                res=error.Response as HttpWebResponse;
                if(res==null)throw new Notice("未收到 HTTP 响应 · "+timer.ElapsedMilliseconds+" ms · "+error.Status);
            }
            int code=(int)res.StatusCode;
            string result=code==200?"已连通":code==401||code==403?"认证或权限不足":code==404?"未提供模型列表":code==429?"请求受限":"未通过，不跟随重定向";
            var answer=new Endpoint{Code=code,Summary="HTTP "+code+"  ·  "+timer.ElapsedMilliseconds+" ms  ·  "+result};
            if(models&&code==200){
                using(var reader=new StreamReader(res.GetResponseStream(),Encoding.UTF8)){
                    char[] block=new char[8192];var buf=new StringBuilder();int n;
                    while((n=reader.Read(block,0,block.Length))>0){
                        if(buf.Length+n>4194304||timer.ElapsedMilliseconds>15000)throw new Notice("模型列表过大或超时。");
                        buf.Append(block,0,n);
                    }
                    answer.Models=Parse(buf.ToString(),secret);
                }
            }
            return answer;
        }finally{if(res!=null)res.Dispose();req.Abort();}
    }
}
}