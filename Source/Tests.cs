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
internal static class Tests {
    static int count;
    static void Assert(bool ok,string name){
        if(!ok)throw new Exception("Test failed: "+name);
        Console.WriteLine("PASS "+(++count)+" "+name);
    }
    static void Block(Action a,string label){
        try{a();}catch(Notice){Assert(true,label);return;}
        Assert(false,label);
    }
    static void Render(Shell s,string path){
        var surface=(FrameworkElement)s.Content;
        surface.Measure(new Size(1048,742));surface.Arrange(new Rect(0,0,1048,742));surface.UpdateLayout();
        var bmp=new RenderTargetBitmap(1048,742,96,96,PixelFormats.Pbgra32);bmp.Render(surface);
        PngBitmapEncoder save=new PngBitmapEncoder();save.Frames.Add(BitmapFrame.Create(bmp));
        using(var w=File.Create(path))save.Save(w);
        Assert(new FileInfo(path).Length>8000,"WPF "+Path.GetFileName(path));
    }
    [STAThread] static int Main(string[] args){
        if(args.Length==1&&args[0]=="--child"){
            var dir=Environment.GetEnvironmentVariable("CODEX_HOME");
            if(Environment.GetEnvironmentVariable("OPENAI_API_KEY")!=null)return 2;
            if(Environment.GetEnvironmentVariables().Keys.Cast<string>().Count(n=>n.StartsWith("CSW_KEY_"))!=1)return 3;
            File.WriteAllText(Path.Combine(dir,"child.ok"),"ok");Thread.Sleep(400);return 0;
        }
        try{
            Run();Console.WriteLine("TOTAL "+count);return 0;
        }catch(Exception e){Console.WriteLine(e.GetType().Name);if(e.GetType()==typeof(Exception)||e is Notice)Console.WriteLine(e.Message);
            Console.WriteLine(e.StackTrace);if(e.InnerException!=null)Console.WriteLine(e.InnerException.GetType().Name);return 1;}
    }
    static void Run(){
        string root=Path.Combine(Environment.CurrentDirectory,"run-"+Guid.NewGuid().ToString("N").Substring(0,10));
        Directory.CreateDirectory(root);Console.WriteLine(Path.GetFileName(root));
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
        ui.Close();app.Shutdown();
    }
}
}
