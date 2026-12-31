using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Threading;

namespace CodexSwitch{
internal static partial class Tests {
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]static extern bool FreeConsole();
    static int count;
    static void Assert(bool ok,string name){
        if(!ok)throw new Exception("Test failed: "+name);
        Console.WriteLine("PASS "+(++count)+" "+name);
    }
    static void Block(Action a,string label){
        try{a();}catch(Notice){Assert(true,label);return;}
        Assert(false,label);
    }
    static void Render(Shell s,string path,double scale=1,int width=1048,int height=742){
        var surface=(FrameworkElement)s.Content;
        surface.Measure(new Size(width,height));surface.Arrange(new Rect(0,0,width,height));surface.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)(width*scale),(int)(height*scale),96*scale,96*scale,PixelFormats.Pbgra32);bmp.Render(surface);
        PngBitmapEncoder save=new PngBitmapEncoder();save.Frames.Add(BitmapFrame.Create(bmp));
        using(var w=File.Create(path))save.Save(w);
        Assert(new FileInfo(path).Length>8000,"WPF "+Path.GetFileName(path));
    }
    [STAThread] static int Main(string[] args){
        if(args.Length==1&&args[0]=="--fake-chat"){
            Console.InputEncoding=Store.Utf;Console.OutputEncoding=Store.Utf;
            string text=Console.In.ReadToEnd();
            if(!text.Contains("本地测试"))return 1;
            Console.WriteLine("{\"type\":\"result\",\"result\":\"已收到\"}");return 0;
        }
        if(args.Length==1&&args[0]=="--job-worker"){
            Thread.Sleep(15000);return 0;
        }
        if(args.Length==1&&args[0]=="--job-owner"){
            string dir=Environment.CurrentDirectory;
            var job=new ServiceJob();
            var env=Platform.Clean(dir);
            string exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
            int id=Launch.ConsoleWindow(exe,"--job-worker",dir,env,"test worker",true,job);
            File.WriteAllText(Path.Combine(dir,"worker.pid"),id.ToString());
            GC.KeepAlive(job);
            // Exit with the job handle still open, as on abnormal launcher termination.
            Environment.Exit(0);
        }
        if(args.Length==1&&args[0]=="--child"){
            var dir=Environment.GetEnvironmentVariable("CODEX_HOME");
            if(Environment.GetEnvironmentVariable("OPENAI_API_KEY")!=null)return 2;
            if(Environment.GetEnvironmentVariables().Keys.Cast<string>().Count(n=>n.StartsWith("CSW_KEY_"))!=1)return 3;
            File.WriteAllText(Path.Combine(dir,"child.ok"),"ok");Thread.Sleep(400);return 0;
        }
        if(args.Length==0&&!Console.IsOutputRedirected){
            var launch=new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--suite"){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
            using(var child=Process.Start(launch)){
                string line;while((line=child.StandardOutput.ReadLine())!=null)Console.WriteLine(line);
                child.WaitForExit();return child.ExitCode;
            }
        }
        if(Environment.GetEnvironmentVariable("AI_SWITCH_HUB_TEST")==null)Environment.SetEnvironmentVariable("AI_SWITCH_HUB_TEST","1");
        try{
            Run();Console.WriteLine("TOTAL "+count);return 0;
        }catch(Exception e){Console.WriteLine(e.GetType().Name);if(e.GetType()==typeof(Exception)||e is Notice)Console.WriteLine(e.Message);
            Console.WriteLine(e.StackTrace);if(e.InnerException!=null)Console.WriteLine(e.InnerException.GetType().Name);return 1;}
    }
    static void Run(){
        string root=Path.Combine(Environment.CurrentDirectory,"run-"+Guid.NewGuid().ToString("N").Substring(0,10));
        Directory.CreateDirectory(root);Console.WriteLine(Path.GetFileName(root));
        string portableTarget=Path.Combine(root,"portable-data"),blockedRoot=Path.Combine(root,"not-a-directory");File.WriteAllText(blockedRoot,"occupied");bool usedPortable;
        Assert(Platform.DataRoot(blockedRoot,portableTarget,out usedPortable)==portableTarget&&usedPortable&&Directory.Exists(portableTarget),"unwritable data root falls back to portable directory");
        var source=Path.Combine(root,"original");Directory.CreateDirectory(source);
        string fake=Guid.NewGuid().ToString("N"),second=Guid.NewGuid().ToString("N");
        string original="model_provider = \"aizex\"\nmodel = \"sample-model\"\nmodel_context_window = 1000000\nmodel_reasoning_effort = \"high\"\n[model_providers.aizex]\nbase_url = \"https://relay.example.invalid/v1\"\n[model_providers.aizex.auth]\ncommand = \"never\"\nargs = [\""+fake+"\"]\n[mcp_servers.sample]\ncommand=\"never\"\n";
        File.WriteAllText(Path.Combine(source,"config.toml"),original);
        Environment.SetEnvironmentVariable("CODEX_HOME",source);
        string how;
        var machine=MachineConfig.Inspect(Platform.Original(out how));
        Assert(machine.Home==source,"process CODEX_HOME overrides original home");
        var appRoot=Path.Combine(root,"isolated");
        var store=new Store(appRoot,machine);
        Assert(store.Data.Items.Count==3&&machine.Model=="sample-model"&&machine.Window==1000000,"Aizex safe import");
        var chat=store.Data.Items[0];var api=store.Data.Items[1].Copy();var proxy=store.Data.Items[2].Copy();
        Assert(store.Data.Items.Select(store.Home).Distinct().Count()==3&&store.Data.Items.All(p=>File.Exists(store.Config(p))),"distinct homes");
        Assert(!store.HasKey(proxy)&&!proxy.Toml().Contains("command"),"no auth import");
        Assert(!chat.Toml().Contains("base_url")&&chat.Toml().Contains("chatgpt")&&!chat.Toml().Contains("env_key"),"official account only");
        Assert(chat.Toml().Contains("approval_policy = \"never\"")&&chat.Toml().Contains("sandbox_mode = \"danger-full-access\"")&&proxy.Toml().Contains("sandbox_mode = \"danger-full-access\""),"all managed Codex profiles default to unsandboxed full access");
        string legacyConfig=store.Config(proxy);File.WriteAllText(legacyConfig,proxy.Toml(false)+"\n[windows]\nsandbox = \"unelevated\"\n");
        store.CheckLaunch(proxy);File.WriteAllText(legacyConfig,proxy.Toml());
        Assert(proxy.Toml().Contains("danger-full-access"),"legacy managed configs remain launchable without losing full access");
        var strictInstall=new Installation{Strict=true};
        Assert(Launch.CodexArgs(strictInstall,false)=="--strict-config --dangerously-bypass-approvals-and-sandbox"&&Launch.CodexArgs(strictInstall,true)=="login","Codex launches unsandboxed with no approvals while login stays separate");
        Block(delegate{store.GetKey(proxy);},"missing relay credential");
        api.Url="https://relay.example.invalid";Block(api.Check,"official endpoint pin");
        api.Url=Profile.Official;
        foreach(var u in new[]{"http://example.net/v1","https://x:y@example.net","https://example.net/?x","https://example.net/#a","https://example.net/\nother"}){
            var q=proxy.Copy();q.Url=u;Block(q.Check,"reject unsafe URL");
        }
        var invalid=proxy.Copy();invalid.Model="x\"\na=1";Block(invalid.Check,"TOML injection");
        store.Save(api,second);store.Save(proxy,fake);
        Assert(store.GetKey(api)==second&&store.GetKey(proxy)==fake,"DPAPI round trip");
        var moved=proxy.Copy();moved.Url="https://different.invalid/v1";
        Block(delegate{store.Save(moved,"");},"reject silent key reuse after endpoint change");
        bool failed=false;try{store.GetKey(moved);}catch(System.Security.Cryptography.CryptographicException){failed=true;}
        Assert(failed,"DPAPI entropy binding");
        Environment.SetEnvironmentVariable("OPENAI_API_KEY",second);
        Environment.SetEnvironmentVariable("CODEX_ACCESS_TOKEN",second);
        Environment.SetEnvironmentVariable("OPENAI_BASE_URL","https://example.invalid");
        Environment.SetEnvironmentVariable("CODEX_SQLITE_HOME",source);
        var pa=Launch.Prepare(store,proxy,root,false);
        var pb=Launch.Prepare(store,api,root,false);
        var pc=Launch.Prepare(store,chat,root,true);
        Assert(!pa.Values.Contains(second)&&!pa.Values.Contains(source)&&!pa.ContainsKey("OPENAI_BASE_URL")&&pa[proxy.Variable]==fake,"relay environment allowlist");
        Assert(!pb.Values.Contains(fake)&&pb[api.Variable]==second&&!pc.Values.Contains(second)&&!pc.Values.Contains(fake),"official environments");
        Block(delegate{Launch.Prepare(store,proxy,root,true);},"relay login blocked");
        string auth=Path.Combine(store.Home(proxy),"auth.json");File.WriteAllText(auth,"{}");
        Block(delegate{store.CheckLaunch(proxy);},"unexpected auth file");File.Delete(auth);
        var local=Path.Combine(root,"project",".codex");Directory.CreateDirectory(local);
        File.WriteAllText(Path.Combine(local,"config.toml"),"");
        Block(delegate{Platform.CheckFolder(Path.GetDirectoryName(local));},"project overlay");
        var more=new Profile{Mode="relay",Name="Second",Url="https://another.invalid/v1"};
        store.Save(more,"");Assert(store.Data.Items.Count==4&&!store.HasKey(more),"extra relay");
        store.RemoveRelay(more.Id);
        Assert(store.Data.Items.Count==3&&Directory.Exists(store.Home(more)),"non-destructive relay removal");
        store.Undo(store.Backups().First());
        Assert(store.Data.Active==more.Id&&store.Data.Items.Count==4,"restore relay");
        store.Select(chat.Id);store.Select(api.Id);var prev=store.Backups().First();store.Undo(prev);
        Assert(store.Data.Active==chat.Id,"selection rollback");
        var change=proxy.Copy();change.Model="new-model";store.Save(change,Guid.NewGuid().ToString("N"));
        store.Undo(store.Backups().First());
        Assert(store.GetKey(store.Data.Items[2])==fake&&File.ReadAllText(store.Config(proxy))==proxy.Toml(),"model and credential version rollback");
        store=new Store(appRoot,machine);
        Assert(store.Data.Active==chat.Id&&store.GetKey(proxy)==fake,"reopen encrypted catalog");
        string tamper=store.Config(more);File.AppendAllText(tamper,"\n[model_providers.other]\n");
        Block(delegate{store.CheckLaunch(more);},"external change blocked");File.WriteAllText(tamper,more.Toml());
        string tail="\n[projects.'C:\\work']\ntrust_level = \"trusted\"\n";
        File.AppendAllText(tamper,tail);more.Model="sample";store.Save(more,"");
        Assert(File.ReadAllText(tamper).EndsWith(tail),"retain project trust");
        string uiPrefs="\n[tui]\nscreen_reader_detection_done = true\n\n[windows]\nsandbox = \"unelevated\"\n";
        File.AppendAllText(tamper,uiPrefs);store.CheckLaunch(more);more.Model="another-model";store.Save(more,"");
        Assert(File.ReadAllText(tamper).EndsWith(uiPrefs),"preserve first-run CLI tables across relaunch and edits");
        Assert(Directory.GetFiles(Path.Combine(appRoot,"snapshots"),"*.toml.dpapi").Length>0,"encrypted pre-write TOML");
        File.AppendAllText(tamper,"[model_providers.fake]\n");
        Block(delegate{store.CheckLaunch(more);},"reject injected provider after CLI tables");
        File.WriteAllText(tamper,more.Toml()+tail+uiPrefs);
        File.Copy(store.Index,Path.Combine(appRoot,"pending.dat"));store=new Store(appRoot,machine);
        Assert(!File.Exists(Path.Combine(appRoot,"pending.dat")),"journal replay");
        Assert(!Directory.GetFiles(appRoot,"*.tmp",SearchOption.AllDirectories).Any(),"atomic replacement cleanup");
        Assert(Directory.GetFiles(appRoot,"*",SearchOption.AllDirectories).All(f=>{
            string t=Encoding.UTF8.GetString(File.ReadAllBytes(f));return !t.Contains(fake)&&!t.Contains(second);
        }),"no plaintext fixtures in vault, TOML or snapshots");
        Assert(File.ReadAllText(Path.Combine(source,"config.toml"))==original,"original config untouched");
        var install=new Installation();var probe=Path.Combine(root,"probe");Directory.CreateDirectory(probe);install.Detect(probe);
        Console.WriteLine("CLI "+install.Version+" / desktop "+install.Desktop+" / "+install.Extension);
        Assert(install.Cli!=""&&install.Login&&install.Strict&&install.App,"signed local CLI capability probe");
        int statusCode;
        Platform.RunReadOnly(install.Cli,"login status",root,store.Home(chat),out statusCode);
        Assert(statusCode==1&&!File.Exists(Path.Combine(store.Home(chat),"auth.json")),"fresh account home remains signed out");
        foreach(var profile in store.Data.Items){
            int code;
            var result=Platform.RunReadOnly(install.Cli,"features list",root,store.Home(profile),out code);
            Assert(code==0&&result.Length>0,"Codex features list "+profile.Mode);
        }
        var exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
        Assert(!Publisher.OpenAI(exe),"unsigned CLI rejected");
        int a=Launch.ConsoleWindow(exe,"--child",root,pa,"Switch test A");
        int b=Launch.ConsoleWindow(exe,"--child",root,pb,"Switch test B");
        for(int i=0;i<80&&(!File.Exists(Path.Combine(store.Home(proxy),"child.ok"))||!File.Exists(Path.Combine(store.Home(api),"child.ok")));i++)Thread.Sleep(100);
        Assert(a!=b&&File.Exists(Path.Combine(store.Home(proxy),"child.ok"))&&File.Exists(Path.Combine(store.Home(api),"child.ok")),"two native children with separate environments");
        var app=new Application();
        proxy.Name="示例中转站";store.Save(proxy,"");
        more.Name="备用中转站";store.Save(more,"");
        var ui=new Shell(store,machine,"测试环境",false,@"D:\Projects\Demo");ui.install=install;
        ui.Choose(proxy.Id);Render(ui,Path.Combine(root,"light.png"));
        store.SetTheme(true);ui.Draw();Render(ui,Path.Combine(root,"dark.png"));
        ui.Choose(chat.Id);Render(ui,Path.Combine(root,"chat.png"));
        string marker=Path.Combine(store.Home(chat),"auth.json");
        File.WriteAllText(marker,"{}");
        Assert(ui.RefreshLoginIndicator().Contains("已有认证文件"),"refresh auth file indicator after returning");
        File.Delete(marker);
        Assert(ui.RefreshLoginIndicator().Contains("待登录"),"refresh indicator after sign-out");
        ui.Page=1;ui.Draw();Render(ui,Path.Combine(root,"system.png"));
        ui.Page=2;ui.Draw();Render(ui,Path.Combine(root,"history.png"));
        var ga=ui.agy;var gs=ga.Store;
        ga.Settings=Path.Combine(root,"sample.json");File.WriteAllText(ga.Settings,"{\"modelProvider\":\"gemini\"}");
        ga.CacheRoot=Path.Combine(root,"marketplaces");
        string shared=File.ReadAllText(ga.Settings);
        var user=gs.Data.Items[0];var gapi=gs.Data.Items[1].Copy();
        Environment.SetEnvironmentVariable("GOOGLE_GEMINI_BASE_URL","https://other.invalid");
        Environment.SetEnvironmentVariable("GEMINI_API_KEY",second);
        var ge=ga.Prepare(user,root,false);
        Assert(!ge.ContainsKey("GEMINI_API_KEY")&&!ge.ContainsKey("GOOGLE_GEMINI_BASE_URL")&&!ge.ContainsKey("CODEX_HOME")&&!ge.ContainsKey("OPENAI_API_KEY"),"Google account clean environment");
        Assert(Directory.Exists(ga.CacheRoot)&&ga.CacheRecovery=="","missing marketplace cache directory created");
        Assert(AntigravityAdapter.Arguments(user).Contains("modelProvider\\\":\\\"\\\""),"per-session default Google account");
        gs.Save(gapi,second);ge=ga.Prepare(gapi,root,false);
        Assert(ge["GEMINI_API_KEY"]==second&&!ge.ContainsKey("GOOGLE_GEMINI_BASE_URL"),"Gemini API official endpoint");
        var relay=new Profile{Gemini=true,Name="示例中转站",Mode="relay",Url="https://relay.example.invalid",Model="demo-unit",Note="演示配置"};
        gs.Save(relay,fake);
        var extra=new Profile{Gemini=true,Name="备用中转站",Mode="relay",Url="https://second.invalid"};
        gs.Save(extra,"");gs.Select(relay.Id);
        Assert(gs.Data.Items.Count==4&&gs.Data.Active==relay.Id,"multiple Gemini providers");
        ge=ga.Prepare(relay,root,false);
        Assert(ge["GOOGLE_GEMINI_BASE_URL"]==relay.Url&&ge["GEMINI_API_KEY"]==fake&&!ge.Values.Contains(second),"relay endpoint and key isolation");
        string marketDir=Path.Combine(ga.CacheRoot,"antigravity-plugins-official");Directory.CreateDirectory(marketDir);
        string market=Path.Combine(marketDir,"marketplace.json");File.WriteAllText(market,"{}");
        File.SetAttributes(market,File.GetAttributes(market)|FileAttributes.ReadOnly);
        ga.Prepare(relay,root,false);
        Assert(File.Exists(market)&&(File.GetAttributes(market)&FileAttributes.ReadOnly)==0&&ga.CacheRecovery.Contains("只读"),"read-only marketplace cache self-heals");
        DateTime cachedAt=File.GetLastWriteTimeUtc(market);
        ga.Prepare(relay,root,false);
        Assert(File.GetLastWriteTimeUtc(market)==cachedAt&&ga.CacheRecovery=="","healthy marketplace cache left untouched");
        using(var busy=new FileStream(market,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            ga.Prepare(relay,root,false);
            Assert(File.Exists(market)&&ga.CacheRecovery=="","busy marketplace cache left for its owner");
        }
        string usableCache=ga.CacheRoot,occupied=Path.Combine(root,"occupied-cache-path");File.WriteAllText(occupied,"occupied");
        ga.CacheRoot=Path.Combine(occupied,"marketplaces");
        var privateEnv=ga.Prepare(relay,root,false);string privateHome=privateEnv["USERPROFILE"];privateEnv["HTTPS_PROXY"]="http://127.0.0.1:1";
        Assert(privateHome==Path.Combine(ga.Store.Root,"runtime","gemini-home")&&privateEnv["HOME"]==privateHome&&privateEnv["LOCALAPPDATA"]==Path.Combine(privateHome,"local")&&privateEnv["TEMP"]==Path.Combine(privateHome,"temp")&&privateEnv["GEMINI_API_KEY"]==fake&&privateEnv["GOOGLE_GEMINI_BASE_URL"]==relay.Url&&ga.CacheRecovery.Contains("独立运行目录"),"relay uses writable private profile when shared cache is unavailable");
        Block(delegate{ga.Prepare(user,root,false);},"official account reports unavailable shared marketplace cache");
        ga.CacheRoot=usableCache;
        var agArgs=AntigravityAdapter.Arguments(relay);
        Assert(agArgs.Contains("--no-server")&&agArgs.Contains("customModelsConfig")&&!agArgs.Contains(fake),"session-only models without secrets");
        var candidates=ModelList.Parse("Fetching available models...\ngemini-4-neon-high\tGemini 4 Neon (High)\ngemini-4-neon-low\tGemini 4 Neon (Low)\r\ndemo-unit\tDemo");
        Assert(candidates.Choices("gemini-4-neon").SequenceEqual(new[]{"","low","high"})&&candidates.Choices("demo-unit").Length==1,"dynamic variant effort choices");
        var option=relay.Copy();option.Model="gemini-4-neon";option.Effort="high";
        Assert(AntigravityAdapter.Arguments(option).EndsWith("--model gemini-4-neon --effort high"),"terminal model and effort flags");
        var hubargs=AntigravityAdapter.HubArgs(user,4411);
        Assert(hubargs=="--hub --hub-port 4411 --settings \"{\\\"modelProvider\\\":\\\"\\\"}\"","Google account Hub flags only");
        Block(delegate{AntigravityAdapter.HubArgs(option,4411);},"reject relay Hub before launch");
        Block(delegate{AntigravityAdapter.HubArgs(gapi,4411);},"reject API-key Hub before launch");
        Block(delegate{AntigravityAdapter.HubArgs(user,70000);},"reject out of range hub port");
        var fixture="http://localhost:4411/#t="+Guid.NewGuid().ToString("N");
        Assert(HubSession.Extract("Open "+fixture+" ",4411)==fixture&&HubSession.Extract(fixture,4410)==null&&HubSession.Extract(fixture.Replace("localhost","example.invalid"),4411)==null,"loopback URL parser and wrong endpoint rejection");
        Block(delegate{gs.Save(api,"");},"reject wrong adapter");
        Block(delegate{ga.Prepare(relay,root,true);},"reject relay login");
        var bad=relay.Copy();bad.Url+="/v1/chat/completions";Block(bad.Check,"reject OpenAI chat protocol");
        bad=relay.Copy();bad.Window=123;Block(bad.Check,"hide unsupported Gemini context");
        bad=relay.Copy();bad.Model="https://other.invalid";Block(bad.Check,"reject model URI");
        Assert(File.ReadAllText(ga.Settings)==shared,"shared settings unchanged");
        File.WriteAllText(ga.Settings,"{\"customModelsConfig\":{}}");Block(delegate{ga.Prepare(gapi,root,false);},"shared custom model conflict");
        File.WriteAllText(ga.Settings,shared);
        gs.Select(user.Id);gs.Undo(gs.Backups().First());
        var restart=new Store(gs.Root,machine,ClientKind.agy);
        Assert(restart.Data.Active==relay.Id&&restart.GetKey(restart.Data.Items[2])==fake,"Gemini rollback and persistence");
        Assert(Directory.GetFiles(gs.Root,"*",SearchOption.AllDirectories).All(f=>!Encoding.UTF8.GetString(File.ReadAllBytes(f)).Contains(fake)),"Gemini storage plaintext check");
        ga.Detect(probe);
        if(ga.Info.Cli!=""){
            Assert(ga.Session&&ga.Model&&ga.Info.Login,"signed agy session capabilities");
            Assert(ga.Hub&&ga.Effort&&ga.Models,"Hub models effort flags present");
            var check=new ProcessStartInfo(ga.Info.Cli,agArgs+" models"){WorkingDirectory=probe,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
            check.EnvironmentVariables.Clear();
            foreach(var v in ge)check.EnvironmentVariables[v.Key]=v.Value;
            foreach(string k in new[]{"USERPROFILE","APPDATA","LOCALAPPDATA","HOME"})check.EnvironmentVariables[k]=probe;
            check.EnvironmentVariables["HTTPS_PROXY"]="http://127.0.0.1:1";
            using(var proc=Process.Start(check)){
                var output=proc.StandardOutput.ReadToEndAsync();var error=proc.StandardError.ReadToEndAsync();
                if(!proc.WaitForExit(15000)){proc.Kill();throw new Exception("agy model check timeout");}
                Assert(proc.ExitCode==0&&(output.Result+error.Result).Contains("demo-unit"),"real agy models reads simulated session overlay");
            }
            var isolated=new ProcessStartInfo(ga.Info.Cli,agArgs+" models"){WorkingDirectory=probe,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
            isolated.EnvironmentVariables.Clear();
            foreach(var v in privateEnv)isolated.EnvironmentVariables[v.Key]=v.Value;
            using(var proc=Process.Start(isolated)){
                var output=proc.StandardOutput.ReadToEndAsync();var error=proc.StandardError.ReadToEndAsync();
                if(!proc.WaitForExit(15000)){proc.Kill();throw new Exception("agy isolated model check timeout");}
                Assert(proc.ExitCode==0&&(output.Result+error.Result).Contains("demo-unit")&&Directory.Exists(Path.Combine(privateHome,".gemini","antigravity-cli")),"real agy models works in private fallback profile");
            }
            if(Environment.GetEnvironmentVariable("AI_SWITCH_HUB_TEST")=="1"){
                if(!Console.IsOutputRedirected)throw new Exception("Pipe test output before running the hidden Hub test");
                FreeConsole();
                var socket=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);socket.Start();
                int hubPort=((System.Net.IPEndPoint)socket.LocalEndpoint).Port;socket.Stop();
                // Only the signed-in Google account path supports Hub model discovery.
                var he=ga.Prepare(user,root,false);
                check.EnvironmentVariables.Clear();
                foreach(var v in he)check.EnvironmentVariables[v.Key]=v.Value;
                foreach(string k in new[]{"USERPROFILE","APPDATA","LOCALAPPDATA","HOME"})check.EnvironmentVariables[k]=probe;
                check.EnvironmentVariables["HTTPS_PROXY"]="http://127.0.0.1:1";
                check.Arguments=AntigravityAdapter.HubArgs(user,hubPort);
                var h=new HubSession();
                try{
                    h.Start(check,hubPort,"test").GetAwaiter().GetResult();
                    Assert(h.Ready,"real hidden Hub supplied a local authenticated URL");
                    System.Threading.Tasks.Task<bool> checkOpen=null;
                    h.Open(delegate(string safeUrl){
                        checkOpen=System.Threading.Tasks.Task.Run(delegate{
                            if(safeUrl.Contains("#")||safeUrl.Contains("?"))return false;
                            var req=(System.Net.HttpWebRequest)System.Net.WebRequest.Create(safeUrl);
                            req.Proxy=null;req.AllowAutoRedirect=false;req.Timeout=5000;
                            using(var res=(System.Net.HttpWebResponse)req.GetResponse()){
                                return (int)res.StatusCode==302&&HubSession.Extract(res.Headers["Location"],hubPort)!=null;
                            }
                        });
                    }).GetAwaiter().GetResult();
                    Assert(checkOpen.Result,"one-use local handoff without Hub fragment on browser command line");
                }finally{h.Stop();}
                Assert(!h.Running,"Hub stop");
            }
        }else Console.WriteLine("SKIP signed agy unavailable");
        ui.Switch(ClientKind.agy);Render(ui,Path.Combine(root,"gemini.png"),1.25);
        store.SetTheme(false);ui.Page=3;ui.Draw();Render(ui,Path.Combine(root,"dashboard.png"),1.5);
        Extra(ui,root,probe,store,proxy,machine,ga);
        ui.Close();app.Shutdown();
    }
}
}
