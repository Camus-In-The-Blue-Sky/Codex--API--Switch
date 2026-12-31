using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Web.Script.Serialization;

namespace CodexSwitch {
internal static partial class Tests {
    static void Legacy(string root,MachineConfig original,ClientKind kind){
        string folder=Path.Combine(root,"legacy-"+kind);
        var store=new Store(folder,original,kind);
        var p=store.Data.Items[1].Copy();string marker=Guid.NewGuid().ToString("N");store.Save(p,marker);
        var j=new JavaScriptSerializer();
        string data=j.Serialize(store.Data).Replace("\"Client\":\""+kind+"\",","");
        Assert(!data.Contains("\"Client\""),"legacy "+kind+" fixture lacks Client");
        Store.Atomic(store.Index,ProtectedData.Protect(Store.Utf.GetBytes(data),Store.Utf.GetBytes("CodexSwitch/1/catalog"),DataProtectionScope.CurrentUser));
        var reopened=new Store(folder,original,kind);
        var item=reopened.Data.Items[1];
        Assert(item.Agent==kind&&item.Gemini==(kind==ClientKind.agy)&&reopened.GetKey(item)==marker,"read legacy "+kind+" catalog and vault");
        string entropy="CodexSwitch/1/"+(kind==ClientKind.agy?"agy|":"")+item.Id+"|"+item.Mode+"|"+item.Url+"|"+item.Secret;
        Assert(Store.Utf.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(folder,"vault",item.Secret+".bin")),Store.Utf.GetBytes(entropy),DataProtectionScope.CurrentUser))==marker,"2.0 entropy "+kind);
        string path=Path.Combine(folder,"snapshots","20261210-220000-0000000-aaaaaa.dat");
        File.Copy(store.Index,path);reopened.Select(item.Id);reopened.Undo(path);
        Assert(reopened.GetKey(reopened.Data.Items[1])==marker&&reopened.Data.Active==store.Data.Active,"2.0 snapshot rollback "+kind);
    }
    static void Extra(Shell ui,string root,string probe,Store store,Profile relay,MachineConfig machine,AntigravityAdapter agy){
        var exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
        var si=new ProcessStartInfo(exe,"--fake-chat"){UseShellExecute=false,WorkingDirectory=root,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
        si.EnvironmentVariables.Clear();foreach(var kv in Platform.Clean(root))si.EnvironmentVariables[kv.Key]=kv.Value;
        using(var child=Process.Start(si)){
            var answer=ChatProtocol.Run(child,"本地测试",true).GetAwaiter().GetResult();
            Assert(answer=="已收到","GUI UTF-8 prompt and reply over real anonymous pipes");
        }
        si.Arguments="--job-owner";
        using(var owner=Process.Start(si)){
            Assert(owner.WaitForExit(6000)&&owner.ExitCode==0,"job owner launched a suspended child and exited");
        }
        int pid=int.Parse(File.ReadAllText(Path.Combine(root,"worker.pid")));
        bool gone=false;
        try{using(var worker=Process.GetProcessById(pid))gone=worker.WaitForExit(2000);}catch(ArgumentException){gone=true;}
        Assert(gone,"Windows closes service child after owner process exit");
        string how="";
        Assert(Platform.OutsideManagedHome(store.Home(relay),store.Root,ref how)==Path.Combine(Platform.User,".codex"),"launcher started from isolated parent session");
        Assert(store.Data.Items[0].Toml().Contains("keyring")&&Launch.CodexArgs(ui.install,true,store.Data.Items[0]).Contains("keyring"),"new Codex login uses OS credential store");
        Assert(ui.agents.Count==3&&ui.agents.All(x=>x.Key==x.Value.Store.Agent)&&ui.dsh.Capabilities.HasFlag(Features.Web)&&!agy.Capabilities.HasFlag(Features.Context),"adapter registry and capability flags");
        Legacy(root,machine,ClientKind.codex);Legacy(root,machine,ClientKind.agy);
        Assert(Store.TrustTail("[history]\npersistence = 'save-all'\n[analytics]\nenabled = false\n[tui]\nnew_style = 3\n[projects.'C:\\src']\ntrust_level='trusted'\n[features]\nfuture_flag=true\n[windows]\nsandbox='elevated'\n[notice]\nhide_next=true"),"upstream benign scalar keys");
        foreach(string bad in new[]{"model_provider='x'","[model_providers.extra]","[history.auth]","[features]\ncommand='a'","[shell_environment_policy]","[tui]\nbase_url='a'","[history]\nenv_key='a'","[notice]\napproval_policy='never'","[windows]\nsandbox_mode='danger-full-access'","[history]\nfoo.command='a'","[tui]\nx='''\n[model_providers.attacker]\n'''"}){
            Assert(!Store.TrustTail(bad),"guard managed routing "+bad.Split('\n').Last());
        }
        var original=store.Data.Items.Single(x=>x.Id==relay.Id).Copy();
        File.AppendAllText(store.Config(original),"\n[model_providers.test]\n");
        Block(()=>store.CheckLaunch(original),"tamper blocked before recovery");
        store.Rebuild(original);store.CheckLaunch(original);
        Assert(File.ReadAllText(store.Config(original))==original.Toml(),"managed header rebuilt");
        original.Workspace=true;store.Save(original,"");
        Assert(!original.Toml().Contains("danger-full-access")&&original.Toml().Contains("on-request")&&Launch.CodexArgs(ui.install,false,original).Contains("workspace-write"),"workspace approval TOML and CLI");
        int code;
        Platform.RunReadOnly(ui.install.Cli,"features list",root,store.Home(original),out code);
        Assert(code==0,"signed CLI parses workspace permission profile");
        original.Workspace=false;store.Save(original,"");
        Assert(Launch.CodexArgs(ui.install,false,original).Contains("bypass")&&original.Toml().Contains("danger-full-access"),"restore unrestricted mode");
        var settings=new Preferences();var env=Platform.Clean("");
        Environment.SetEnvironmentVariable("HTTPS_PROXY","http://127.0.0.1:8888");Environment.SetEnvironmentVariable("NODE_EXTRA_CA_CERTS","test-ca");
        NetworkPolicy.Apply(env,settings,original);
        Assert(!env.ContainsKey("HTTPS_PROXY")&&!env.ContainsKey("NODE_EXTRA_CA_CERTS"),"direct proxy isolation");
        settings.Proxy="inherit";NetworkPolicy.Apply(env,settings,original);
        Assert(env["HTTPS_PROXY"].EndsWith(":8888")&&env["NODE_EXTRA_CA_CERTS"]=="test-ca","inherit proxies and CA");
        original.Proxy="custom";original.ProxyUrl="http://localhost:8181";NetworkPolicy.Apply(env,settings,original);
        Assert(new[]{"HTTP_PROXY","HTTPS_PROXY","ALL_PROXY"}.All(k=>env[k]==original.ProxyUrl),"per-provider custom proxy");
        Environment.SetEnvironmentVariable("NODE_EXTRA_CA_CERTS",null);
        Block(()=>NetworkPolicy.Validate("custom","http://name:test@localhost",false),"no credentials in proxy URLs");
        string exported=Transfer.Export(original);
        Assert(!exported.Contains(original.Secret)&&!exported.Contains("Secret")&&!exported.Contains(original.ProxyUrl)&&!exported.Contains(original.Id),"sanitized export");
        var imported=Transfer.Import(exported,ClientKind.codex);
        Assert(imported.Id!=original.Id&&imported.Secret==""&&imported.Model==original.Model&&imported.Url==original.Url,"import assigns new identity");
        Block(()=>Transfer.Import(exported,ClientKind.dsh),"wrong client import");
        Assert(Shell.TrayText(new string('a',62)+"🚀").Length==62&&Shell.TrayText(new string('a',100)).Length==63,"tray tooltip Unicode trimming");
        for(int i=0;i<12;i++)settings.Visit("p"+i);
        settings.Visit("p10");settings.Pinned.Add("p4");settings.Save(root);
        Assert(Preferences.Read(root).Recent.Count==10&&settings.Recent.First()=="p10"&&Preferences.Read(root).Pinned.Contains("p4"),"recent projects, pin and encrypted preferences");
        var folder=Path.Combine(root,"rotation");Directory.CreateDirectory(folder);
        for(int i=0;i<59;i++){File.WriteAllText(Path.Combine(folder,"project.dat."+i.ToString("D2")+".bak"),"");File.WriteAllText(Path.Combine(folder,i.ToString("D2")+".dat"),"");}
        Store.Trim(folder,"project.dat.*.bak",5);Store.Trim(folder,"*.dat",50);
        Assert(Directory.GetFiles(folder,"*.bak").Length==5&&File.Exists(Path.Combine(folder,"project.dat.58.bak")),"project backup retention");
        Assert(Directory.GetFiles(folder,"*.dat").Length==50&&File.Exists(Path.Combine(folder,"58.dat")),"snapshot retention");
        for(int i=0;i<60;i++){
            string label="20261230-133000-"+i.ToString("D7")+(i%2==0?"-abcdef.dat":"-"+Guid.NewGuid().ToString("N")+".toml.dpapi");
            File.WriteAllText(Path.Combine(folder,label),"");
        }
        Store.TrimSnapshots(folder);
        Assert(Directory.GetFiles(folder,"20261230-*").Length==50&&Directory.GetFiles(folder,"*.bak").Length==5,"mixed snapshot cap and unrelated files retained");
        Assert(Endpoint.Parse("{\"data\":[{\"id\":\"sample\"},{\"id\":\"x?q\"},{\"id\":\"fixture\"}]}","fixture").SequenceEqual(new[]{"sample"}),"model response filtering");
        Assert(Shell.Bundled(ui.install,probe).Length>0,"real signed Codex bundled model list");
        Assert(ChatProtocol.Arguments(original,agy).Contains("--ephemeral")&&ChatProtocol.Arguments(agy.Current,agy).Contains("--input-format stream-json")&&agy.Access.Contains("skip-permissions"),"GUI CLI routing and agy permissions");
        Assert(ChatProtocol.Answer("{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"hello\"}]}}")=="hello"&&ChatProtocol.Input("line\n2",true).Contains("\\n"),"GUI stream JSON fixture");
        var d=ui.dsh;
        Store.Make(Path.Combine(d.Store.Root,"probe"));
        d.Detect(Path.Combine(d.Store.Root,"probe"));
        var profile=new Profile{Agent=ClientKind.dsh,Mode="relay",Name="演示中转站",Provider="demo-station",Url="https://relay.example.invalid/v1",Model="demo-model",Effort="high"};
        string secret=Guid.NewGuid().ToString("N");
        var invalid=profile.Copy();invalid.Provider="a'\npatch";Block(invalid.Check,"DSH provider injection");
        invalid=profile.Copy();invalid.Model="";Block(invalid.Check,"DSH requires model");
        d.Store.Save(profile,secret);
        var round=new Store(d.Store.Root,machine,ClientKind.dsh);
        Assert(round.GetKey(round.Data.Items.Last())==secret,"DSH independent DPAPI vault");
        var vars=d.Prepare(profile);string overlay=vars["CSW_DSH_PATCH"];string patch=File.ReadAllText(overlay);
        Assert(vars[profile.Variable]==secret&&vars["DSH_HOME"]==d.Store.Home(profile)&&vars["DSH_PERMISSION_MODE"]=="danger-full-access"&&!vars.ContainsKey("CODEX_HOME"),"isolated DSH home and permissions");
        Assert(!patch.Contains(secret)&&patch.Contains(profile.Variable)&&patch.Contains(profile.Protocol)&&patch.Contains("reasoningEffort"),"no plaintext in YAML overlay");
        var update=profile.Copy();update.Model="alternate";
        Assert(d.Prepare(update)["CSW_DSH_PATCH"]!=overlay&&File.ReadAllText(overlay)==patch,"existing DSH terminals retain their original patch");
        Assert(!d.Prepare(d.Store.Data.Items.First()).ContainsKey("DEEPSEEK_API_KEY"),"DSH account has no injected key");
        var api=d.Store.Data.Items[1].Copy();d.Store.Save(api,secret);
        Assert(d.Prepare(api)["DEEPSEEK_API_KEY"]==secret,"DeepSeek official API key variable");
        Assert(DshAdapter.Extract("http://127.0.0.1:4500/",4500)!=null&&DshAdapter.Extract("http://example.org:4500/",4500)==null&&DshAdapter.Extract("http://127.0.0.1:45001",4500)==null,"DSH loopback only");
        if(File.Exists(@"E:\DSH\DeepSeek Harness.exe"))Assert(d.Signed,"DeepSeek Authenticode publisher");
        if(d.Signed){
            Assert(d.Info.Version!=""&&d.Info.Cli!="","real DSH --version and --help "+d.Info.Version);
            string dump=DshAdapter.Probe(d.Info.Cli,vars["DSH_HOME"],"--patch \""+overlay+"\" --profile web --dump-config",out code);
            Assert(code==0&&dump.Contains(profile.Provider)&&dump.Contains(profile.Model)&&dump.Contains(profile.Variable)&&!dump.Contains(secret),"real DSH --dump-config composed relay");
            dump=DshAdapter.Probe(d.Info.Cli,vars["DSH_HOME"],"--patch \""+overlay+"\" --profile headless --dump-config",out code);
            Assert(code==0&&dump.Contains(profile.Provider)&&dump.Contains(profile.Variable),"real DSH headless terminal overlay");
            if(Environment.GetEnvironmentVariable("AI_SWITCH_HUB_TEST")=="1"){
                var socket=new TcpListener(IPAddress.Loopback,0);socket.Start();
                int port=((IPEndPoint)socket.LocalEndpoint).Port;
                var service=new HubSession{Web=true};
                try{
                    bool busy=false;try{service.Start(d.Web(profile,root,port),port,"test").GetAwaiter().GetResult();}catch(Notice){busy=true;}
                    Assert(busy&&!service.Running,"DSH port collision rejected");
                }finally{socket.Stop();}
                try{
                    service.Start(d.Web(profile,root,port),port,"test").GetAwaiter().GetResult();
                    Assert(service.Ready,"real DSH Web loopback startup with custom provider");
                    System.Threading.Tasks.Task<bool> http=null;
                    service.Open(delegate(string path){
                        http=System.Threading.Tasks.Task.Run(delegate{
                            if(path.Contains("?")||path.Contains("#"))return false;
                            var req=(HttpWebRequest)WebRequest.Create(path);req.Proxy=null;req.Timeout=6000;req.CookieContainer=new CookieContainer();
                            req.UserAgent="Mozilla/5.0";req.Accept="text/html";
                            try{
                            using(var response=(HttpWebResponse)req.GetResponse())return response.StatusCode==HttpStatusCode.OK&&response.ResponseUri.Port==port;
                            }catch(WebException e){
                                Console.WriteLine("DSH HTTP "+e.Status+" "+(e.Response==null?"":((HttpWebResponse)e.Response).StatusCode.ToString()));return false;
                            }
                        });
                    }).GetAwaiter().GetResult();
                    Assert(http.Result,"DSH Web one-use handoff and UI HTTP 200");
                }finally{service.Stop();}
                Assert(!service.Running,"DSH Web Job close");
            }
        }
        Assert(!Directory.GetFiles(d.Store.Root,"*",SearchOption.AllDirectories).Where(f=>!Path.GetFileName(f).Equals(".credentials.yaml",StringComparison.OrdinalIgnoreCase)).Any(f=>Encoding.UTF8.GetString(File.ReadAllBytes(f)).Contains(secret)),"DSH vault, profiles and web logs contain no plaintext fixture");
        ui.Switch(ClientKind.dsh);Render(ui,Path.Combine(root,"dsh.png"));
        ui.Page=3;ui.Draw();Render(ui,Path.Combine(root,"home-light.png"));
        store.SetTheme(true);ui.Draw();Render(ui,Path.Combine(root,"home-dark.png"));
        Render(ui,Path.Combine(root,"home-narrow.png"),1,806,745);
        ui.Page=1;ui.Draw();Render(ui,Path.Combine(root,"environment.png"));
        ui.Switch(ClientKind.codex);ui.Choose(original.Id);
        var menu=new ContextMenu{Width=180};
        foreach(string label in new[]{"默认","low","medium","high","xhigh"})menu.Items.Add(new MenuItem{Header=label,IsChecked=label=="high"});
        menu.Measure(new Size(180,300));menu.Arrange(new Rect(new Point(),menu.DesiredSize));menu.UpdateLayout();
        var surface=(Grid)ui.Content;
        var popup=new System.Windows.Shapes.Rectangle{Width=180,Height=menu.DesiredSize.Height,Fill=new VisualBrush(menu),Margin=new Thickness(0,0,185,255),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom};
        Grid.SetColumn(popup,1);surface.Children.Add(popup);
        Render(ui,Path.Combine(root,"editor-menu.png"));
    }
}
}