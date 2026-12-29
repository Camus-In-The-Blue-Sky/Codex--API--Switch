using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CodexSwitch {
internal class ModelList {
    internal static readonly string[] Order={"","none","low","medium","high","xhigh","max"};
    static readonly Regex suffix=new Regex(@"^(.+)-(none|low|medium|high|xhigh|max)$");
    internal static bool Variant(string id){return suffix.IsMatch(id);}
    internal readonly Dictionary<string,List<string>> Map=new Dictionary<string,List<string>>();
    internal string[] Choices(string id){
        List<string> levels;
        if(!Map.TryGetValue(id,out levels))return new[]{""};
        return Order.Where(x=>x==""||levels.Contains(x)).ToArray();
    }
    internal static ModelList Parse(string output){
        var result=new ModelList();
        foreach(string line in Regex.Replace(output,@"\x1b\[[0-9;?]*[A-Za-z]","").Split('\n')){
            var item=Regex.Match(line.Trim(),@"^([A-Za-z0-9][A-Za-z0-9._-]{0,119})\s*\t+\s*(.+)$");
            if(!item.Success)continue;
            string id=item.Groups[1].Value,label=item.Groups[2].Value.Trim();
            if(Profile.Suspicious(id)||id.StartsWith("AIza"))continue;
            var variant=suffix.Match(id);string effort="";
            if(variant.Success&&label.EndsWith("("+variant.Groups[2].Value+")",StringComparison.OrdinalIgnoreCase)){
                effort=variant.Groups[2].Value;id=variant.Groups[1].Value;
            }
            if(!result.Map.ContainsKey(id))result.Map[id]=new List<string>();
            result.Map[id].Add(effort);
            if(result.Map.Count>=300)break;
        }
        return result;
    }
}
internal partial class AntigravityAdapter {
    internal bool Hub,Models,Effort;
    internal const string HubUnsupported="当前版本的 agy Hub 仅支持已登录的 Google 账号加载模型；Gemini API Key 和中转站配置不会进入网页模型列表。请使用终端模式。";
    internal static string HubArgs(Profile p,int port){
        p.Check();Validate(p);
        if(port<1||port>65535)throw new Notice("端口范围为 1–65535。");
        // agy 1.6.5 only populates the Hub catalog for a signed-in Google account.
        // It ignores GEMINI_API_KEY, GOOGLE_GEMINI_BASE_URL and customModelsConfig here.
        if(p.Mode!="chat")throw new Notice(HubUnsupported);
        return "--hub --hub-port "+port+" --settings \"{\\\"modelProvider\\\":\\\"\\\"}\"";
    }
    internal ProcessStartInfo Redirect(Profile p,string dir,int port){
        if(!Session||!Publisher.Signed(Info.Cli,true))throw new Notice("请等待检测完成或检查 Google CLI 签名。");
        if(port==0?!Models:!Hub)throw new Notice("未检测到所需的 agy 功能，请使用终端。");
        if(port>0&&p.Mode!="chat")throw new Notice(HubUnsupported);
        var env=Prepare(p,dir,false);
        var si=new ProcessStartInfo(Info.Cli,port==0?Arguments(p,true)+" models":HubArgs(p,port)){
            UseShellExecute=false,WorkingDirectory=dir,CreateNoWindow=true,RedirectStandardOutput=true,
            RedirectStandardError=true,RedirectStandardInput=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        si.EnvironmentVariables.Clear();
        foreach(var v in env)si.EnvironmentVariables[v.Key]=v.Value;
        return si;
    }
    internal ModelList Query(Profile p,string dir){
        var si=Redirect(p,dir,0);
        using(var proc=Process.Start(si)){
            si.EnvironmentVariables.Clear();
            var stdout=proc.StandardOutput.ReadToEndAsync();var stderr=proc.StandardError.ReadToEndAsync();
            if(!proc.WaitForExit(25000)){proc.Kill();throw new Notice("模型获取超时，请检查登录和网络。");}
            if(proc.ExitCode!=0)throw new Notice("agy models 未成功，请检查当前供应商的认证状态。");
            var list=ModelList.Parse(stdout.Result+"\n"+stderr.Result);
            if(list.Map.Count==0)throw new Notice("未识别到模型，可手动填写或在终端使用 /model。");
            return list;
        }
    }
}
internal sealed class HubSession {
    Process child;
    string link;
    internal int Port;
    internal string Owner;
    internal bool Running {get{return child!=null&&!child.HasExited;}}
    internal bool Ready {get{return Running&&link!=null;}}
    internal static string Extract(string line,int port){
        if(line==null||line.Length>16384)return null;
        string clean=Regex.Replace(line,@"\x1B\[[0-9;?]*[A-Za-z]","");
        foreach(Match m in Regex.Matches(clean,@"http://(?:localhost|127\.0\.0\.1|\[::1\]):([0-9]{1,5})/?#t=[a-zA-Z0-9_~.%+=/-]{8,2048}(?=\s|$)",RegexOptions.IgnoreCase))
            if(m.Groups[1].Value==port.ToString())return m.Value;
        return null;
    }
    internal void Stop(){
        var p=child;child=null;link=null;
        if(p==null)return;
        try{if(!p.HasExited){p.Kill();p.WaitForExit(2000);}}catch{}finally{p.Dispose();}
    }
    [DllImport("kernel32.dll")]static extern bool AttachConsole(uint pid);
    [DllImport("kernel32.dll")]static extern bool FreeConsole();
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool ReadConsoleOutputCharacter(Microsoft.Win32.SafeHandles.SafeFileHandle file,[Out] char[] text,uint length,int start,out uint count);
    static readonly object attachLock=new object();
    static string ReadOwnHub(Process process,int port){
        lock(attachLock){
            if(process.HasExited||!AttachConsole((uint)process.Id))return null;
            try{
                using(var file=CreateFile("CONOUT$",0x80000000,3,IntPtr.Zero,3,0,IntPtr.Zero)){
                    if(file.IsInvalid)return null;
                    uint n;char[] chars=new char[15000];
                    try{
                        if(!ReadConsoleOutputCharacter(file,chars,(uint)chars.Length,0,out n))return null;
                        return Extract(new string(chars,0,(int)n),port);
                    }finally{Array.Clear(chars,0,chars.Length);}
                }
            }finally{FreeConsole();}
        }
    }
    internal async Task Start(ProcessStartInfo si,int port,string owner){
        if(Running)throw new Notice("已有 Hub 在运行，请先停止。");
        Stop();
        if(System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(x=>x.Port==port))
            throw new Notice("端口已占用，请更换端口。");
        var env=new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string k in si.EnvironmentVariables.Keys)env[k]=si.EnvironmentVariables[k];
        int pid=Launch.ConsoleWindow(si.FileName,si.Arguments,si.WorkingDirectory,env,"AI Dev Switch Hub",true);
        env.Clear();si.EnvironmentVariables.Clear();
        var p=Process.GetProcessById(pid);child=p;Port=port;Owner=owner;
        try{
            for(int i=0;i<180;i++){
                await Task.Delay(250);
                if(child!=p)return;
                if(p.HasExited)break;
                var candidate=ReadOwnHub(p,port);
                if(candidate!=null){link=candidate;return;}
            }
            throw new Notice("未收到带认证片段的本地 Hub 地址，已停止本次启动。可改用终端。");
        }catch{if(child==p)Stop();throw;}
    }
    // Hand off once through loopback. The real fragment is never an argument to a browser process.
    internal async Task Open(Action<string> opener=null){
        if(!Ready)throw new Notice("Hub 尚未就绪。");
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
        try{
            var path="/"+Guid.NewGuid().ToString("N");
            string host="127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port;
            string launchUrl="http://"+host+path;
            if(opener==null)Process.Start(new ProcessStartInfo(launchUrl){UseShellExecute=true});
            else opener(launchUrl);
            var timeout=Task.Delay(18000);
            while(Ready){
                var wait=listener.AcceptTcpClientAsync();
                if(await Task.WhenAny(wait,timeout)!=wait)break;
                using(var c=await wait)using(var stream=c.GetStream()){
                    var buffer=new byte[8192];int n=0;
                    while(n<buffer.Length){
                        var read=stream.ReadAsync(buffer,n,buffer.Length-n);
                        if(await Task.WhenAny(read,timeout)!=read)throw new Notice("浏览器连接超时。");
                        int size=await read;if(size==0)break;n+=size;
                        if(Encoding.ASCII.GetString(buffer,0,n).Contains("\r\n\r\n"))break;
                    }
                    var request=Encoding.ASCII.GetString(buffer,0,n);
                    if(!request.StartsWith("GET "+path+" HTTP/1.1\r\n",StringComparison.Ordinal)||
                       request.IndexOf("\r\nHost: "+host+"\r\n",StringComparison.OrdinalIgnoreCase)<0||!Ready)continue;
                    var reply=Encoding.ASCII.GetBytes("HTTP/1.1 302 Found\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nLocation: "+link+"\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(reply,0,reply.Length);return;
                }
            }
            throw new Notice("默认浏览器未完成打开，请重试。");
        }finally{listener.Stop();}
    }
}
internal partial class Shell {
    readonly HubSession hub=new HubSession();
    string portText="4400",chosenEffort="";
    readonly Dictionary<string,ModelList> catalogs=new Dictionary<string,ModelList>();
    static string Identity(Profile p){return p.Id+"|"+p.Url+"|"+p.Secret;}
    internal void ModelPanel(StackPanel fields,Profile p){
        string id=Identity(p);chosenEffort=p.Effort;
        var effort=Btn("",delegate{});effort.Height=39;
        var fetch=Btn("获取模型",delegate{});fetch.Height=39;fetch.IsEnabled=!adding;
        var hint=Txt("获取当前供应商的 CLI 列表后选择等级，未知能力使用默认。",12,"Sub");
        Action update=delegate{
            ModelList list;bool known=catalogs.TryGetValue(id,out list);
            var levels=known?list.Choices(model.Text.Trim()):new[]{""};
            if(known&&!levels.Contains(chosenEffort))chosenEffort="";
            effort.Content=(chosenEffort==""?"默认":chosenEffort)+"   ▾";
            effort.IsEnabled=agy.Effort&&levels.Length>1;
            if(known)hint.Text=effort.IsEnabled?"按 CLI 返回的模型变体显示等级，列表不代表已验证计费。":"未发现该模型的可选等级，使用客户端默认。";
        };
        model.TextChanged+=delegate{chosenEffort="";update();};update();
        effort.Click+=delegate{
            ModelList list;if(!catalogs.TryGetValue(id,out list))return;
            var menu=new ContextMenu();
            foreach(var val in list.Choices(model.Text.Trim())){
                var mi=new MenuItem{Header=val==""?"默认":val,IsChecked=chosenEffort==val};
                mi.Click+=delegate{chosenEffort=val;dirty=true;update();};menu.Items.Add(mi);
            }
            menu.PlacementTarget=effort;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;
        };
        fetch.Click+=async delegate{
            if(key.Password.Length>0||url.Text.Trim()!=p.Url){Say("请先保存地址和密钥。",true);return;}
            var snapshot=p.Copy();snapshot.Model=model.Text.Trim();snapshot.Effort="";
            fetch.IsEnabled=false;fetch.Content="获取中…";
            try{
                var list=await Task.Run(()=>agy.Query(snapshot,cwd));
                if(editing!=p||Page!=0||!Google)return;
                catalogs[id]=list;update();
                var menu=new ContextMenu{MaxHeight=360};
                foreach(string value in list.Map.Keys){
                    var mi=new MenuItem{Header=value};mi.Click+=delegate{model.Text=value;update();};menu.Items.Add(mi);
                }
                menu.PlacementTarget=fetch;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;
                Say("agy models 返回 "+list.Map.Count+" 组模型。仅为 CLI 候选，不证明中转站可用或计费来源。");
            }catch(Exception ex){if(editing==p)Say(ex is Notice?ex.Message:"未能读取模型，请使用终端 /model。",true);}
            finally{fetch.IsEnabled=true;fetch.Content="获取模型";}
        };
        fields.Children.Add(Gap(Columns(Input("终端模型 ID",model),Columns(Input("推理等级",effort),Input("agy models",fetch)),1.2),0,10));
        fields.Children.Add(Gap(hint,0,6));
    }
    internal UIElement HubPanel(Profile profile){
        bool supported=profile.Mode=="chat";
        var input=new TextBox{Text=portText,MaxLength=5,Width=76};
        input.TextChanged+=delegate{portText=input.Text;};
        var open=Btn(supported?(hub.Running?"重新打开":"启动 Hub"):"仅支持 Google 账号",delegate{});
        var stop=Btn("停止",delegate{},"flat");
        var headline=Txt("浏览器 Hub",16,"Ink",true);
        Action refresh=delegate{
            headline.Text=hub.Running?"Hub  ·  "+hub.Owner+"  /  "+hub.Port:"浏览器 Hub";
            input.IsEnabled=supported&&!hub.Running;stop.IsEnabled=hub.Running;
            if(supported){
                open.Content=hub.Ready?"重新打开":hub.Running?"启动中…":"启动 Hub";open.IsEnabled=!hub.Running||hub.Ready;
            }else{open.Content="仅支持 Google 账号";open.IsEnabled=false;}
        };
        stop.Click+=delegate{hub.Stop();refresh();Say("已停止由本工具启动的 Hub。");};
        open.Click+=async delegate{
            try{
                if(!hub.Running){
                    if(dirty)throw new Notice("请先保存供应商配置。");
                    int port;if(!int.TryParse(portText,out port)||port<1||port>65535)throw new Notice("请输入 1–65535 之间的端口。");
                    var p=Active.Copy();
                    if(p.Mode!="chat")throw new Notice(AntigravityAdapter.HubUnsupported);
                    var pending=hub.Start(agy.Redirect(p,cwd,port),port,p.Name);
                    refresh();Say("等待 agy 输出本地访问地址…");
                    await pending;
                }
                if(!hub.Ready)return;
                await hub.Open();Say("已交给默认浏览器。Hub 的模型和实际计费请在网页中核对。");
            }catch(Exception e){Say(e is Notice?e.Message:"Hub 未能打开，请检查端口或使用终端。",true);}
            finally{refresh();if(Page==0&&Google&&!open.IsLoaded&&!dirty)Draw();}
        };
        refresh();
        var tip=Txt(supported?"仅 Google 账号模式可在网页加载模型；Hub 不接受 --effort，实际计费未验证。":AntigravityAdapter.HubUnsupported,12,"Sub");tip.TextWrapping=TextWrapping.Wrap;
        return Gap(Box(Col(Pair(headline,Row(Txt("端口",13,"Sub"),Gap(input,8,0,10),open,stop)),Gap(tip,0,7)),"Card",14),0,0,0,12);
    }
}
}
