using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Threading.Tasks;
using System.Windows.Media;
using Microsoft.Win32;

namespace CodexSwitch {
internal partial class Shell {
    StackPanel running;
    bool pathsChanged;
    string StartCli(ClientAdapter agent,bool login){
        if(dirty||adding)throw new Notice("请先保存或取消当前编辑。");
        CheckProject();
        int id=agent.Start(cwd,login);
        string label=agent.Title+"  /  "+agent.Current.Name+(login?" 登录":" 终端");
        sessions.Track(id,label);RefreshSessions();
        return label+" · PID "+id+(agent==agy?"  "+agy.CacheRecovery:"");
    }
    void Start(bool login){Say(StartCli(Client,login));}
    void Graphical(ClientAdapter a){
        if(dirty||adding)throw new Notice("请先保存配置。");
        if(a==dsh){OpenService(a);return;}
        CheckProject();Chat(a);
    }
    HubSession Service(ClientAdapter a){return a==dsh?web:hub;}
    async Task<string> StartService(ClientAdapter a){
        var service=Service(a);
        var p=a.Current.Copy();
        if(dirty||adding)throw new Notice("请先保存配置。");
        if(service.Running&&service.ProfileId!=p.Id)throw new Notice("请先在首页停止 "+service.Owner+" 的服务。");
        if(!service.Running){
            CheckProject();
            int port=a==dsh?options.WebPort:options.HubPort;
            var si=a==dsh?dsh.Web(p,cwd,port):agy.Redirect(p,cwd,port);
            service.ProfileId=p.Id;
            await service.Start(si,port,p.Name);
        }
        if(!service.Ready)throw new Notice("服务未就绪或已停止。");
        RefreshSessions();
        await service.Open();
        return a.Title+" · "+p.Name+" · PID "+service.Pid+" / "+service.Port;
    }
    async void OpenService(ClientAdapter a){
        try{Say("正在打开本地服务…");Say(await StartService(a));}
        catch(Exception ex){Say(ex is Notice?ex.Message:"服务未能打开，请检查端口和安装路径。",true);}
        finally{RefreshSessions();}
    }
    string displayed;
    void RefreshSessions(){
        if(Page!=3||running==null)return;
        var items=sessions.List();
        string state=String.Join("|",items)+"|"+web.Pid+web.Ready+"|"+hub.Pid+hub.Ready;
        if(state==displayed)return;
        displayed=state;running.Children.Clear();
        int count=items.Length+(web.Running?1:0)+(hub.Running?1:0);
        running.Children.Add(Txt("运行中   "+count,16,"Ink",true));
        if(count==0)running.Children.Add(Gap(Txt("此处跟踪本次启动的终端、图形任务和托管服务。",13,"Sub"),0,6));
        foreach(string item in items)running.Children.Add(Gap(Txt("●   "+item,13,"Accent"),0,7));
        foreach(var service in new[]{hub,web}){
            if(!service.Running)continue;
            var open=Btn("打开",async delegate{
                try{await service.Open();}catch{Say("网页打开失败。",true);}
            },"flat");open.IsEnabled=service.Ready;
            running.Children.Add(Pair(Txt((service.Ready?"●   ":"启动中  ")+(service.Web?"DSH Web":"agy Hub")+" · "+service.Owner+" · PID "+service.Pid+" / "+service.Port,13,"Accent"),
                Row(open,Btn("停止",delegate{service.Stop();RefreshSessions();},"flat"))));
        }
    }
    UIElement Card(ClientAdapter a){
        Profile p=a.Current;
        var title=Txt(a.Title,18,"Ink",true);
        var marker=new Border{Width=9,Height=9,CornerRadius=new CornerRadius(5),
            Background=new SolidColorBrush(a==codex?Color.FromRgb(26,177,148):a==agy?Color.FromRgb(231,153,64):Color.FromRgb(100,139,248))};
        var heading=Pair(Row(Gap(marker,0,0,8),title),Txt(a.Info.Cli==""?"未检测":a.Info.Version,11,"Sub"));
        var provider=Txt(p.Name,16,"Ink",true);provider.ToolTip=p.Name;
        var modelId=Txt(p.Model==""?"客户端默认":p.Model,13,"Sub");modelId.ToolTip=modelId.Text;
        var state=Txt(p.Mode=="chat"?"官方账号":a.Store.HasKey(p)?"已保存专用密钥":"请先配置密钥",12,"Accent");
        var manage=Btn("配置",()=>Switch(a.Kind),"flat");
        Button secondary=null;
        secondary=Btn(a==dsh?"桌面版":a==agy?"Hub 设置":"选择模型",delegate{
            if(a==dsh)a.Desktop(cwd,false);else if(a==codex)QuickModel(secondary);else Switch(a.Kind);
        },"flat");
        secondary.ToolTip=a==dsh?"打开原环境，隔离入口在本机环境":a==agy?"Google 账号可用 Hub，中转站请用图形对话":"选择后保存为该供应商的启动模型，终端和图形对话共用";
        bool original=a==codex&&p.Mode=="relay"&&!a.Store.HasKey(p)&&String.Equals(orig.Provider,p.Name,StringComparison.OrdinalIgnoreCase);
        if(original)state.Text="原桌面可用 · 隔离启动需填密钥";
        var start=Btn(original?"原桌面":a==dsh?"Web":"图形对话",delegate{
            if(original)a.Desktop(cwd,false);else Graphical(a);
        },"main");
        if(original)start.ToolTip="使用原桌面账号与配置，不应用本工具的模型或权限。";
        var cli=Btn("终端",()=>Say(StartCli(a,false)));
        foreach(var b in new[]{start,cli,manage,secondary})b.Padding=new Thickness(5,8,5,8);
        var panel=new DockPanel();
        var bottom=Col(Columns(manage,secondary),Gap(Columns(cli,start),0,5));
        DockPanel.SetDock(bottom,Dock.Bottom);panel.Children.Add(bottom);
        panel.Children.Add(Col(heading,Gap(provider,0,14),Gap(modelId,0,4),Gap(state,0,5,0,8)));
        return Gap(Box(panel,"Card",15),5,0,5,10);
    }
    async void QuickModel(Button target){
        var p=codex.Current.Copy();target.IsEnabled=false;target.Content="获取中…";
        try{
            var list=await CodexModels(p);
            if(Page!=3||!target.IsLoaded||codex.Current.Id!=p.Id)return;
            var menu=new ContextMenu();
            foreach(string id in new[]{""}.Concat(list.Item1).Concat(new[]{p.Model}).Distinct()){
                var item=new MenuItem{Header=id==""?"客户端默认":id,IsChecked=p.Model==id};
                item.Click+=delegate{Try(delegate{
                    if(codex.Current.Id!=p.Id)throw new Notice("供应商已切换，请重新选择。");
                    var active=codex.Current.Copy();
                    active.Model=id;active.Check();
                    codex.Save(active,"");Draw();
                    Say("已保存 "+active.Name+" 的启动模型。终端和图形对话均使用新选择。");
                });};
                menu.Items.Add(item);
            }
            Popup(target,menu);Say(list.Item2+" · 选择后即保存，也可以在配置页手填模型 ID。");
        }catch(Exception ex){Say(ex is Notice?ex.Message:"模型列表不可用，请在配置页手填。",true);}
        finally{target.IsEnabled=true;target.Content="选择模型";}
    }
    internal void Dashboard(){
        Header("启动首页","新会话使用下方项目目录。可拖入文件夹，或粘贴路径后按 Enter。",Btn("重新检测",Scan));
        var grid=new UniformGrid{Columns=3,Margin=new Thickness(-5,0,-5,0)};
        foreach(var a in agents.Values)grid.Children.Add(Card(a));
        grid.SizeChanged+=delegate{grid.Columns=grid.ActualWidth>=738?3:grid.ActualWidth>=492?2:1;};
        body.Children.Add(grid);
        body.Children.Add(Workspace());
        var choices=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
        foreach(string item in new[]{"Codex","Antigravity","DSH Web","DSH 终端"}){
            var check=new CheckBox{Content=item,IsChecked=options.LaunchSet.Contains(item),Margin=new Thickness(0,5,18,5)};
            check.Click+=delegate{Try(delegate{
                if(check.IsChecked==true)options.LaunchSet.Add(item);else options.LaunchSet.Remove(item);Persist();
            });};choices.Children.Add(check);
        }
        var batch=Btn("并行启动",LaunchSet,"main");
        body.Children.Add(Gap(Box(Pair(choices,batch),"Card",15),0,12));
        running=Col();displayed=null;body.Children.Add(Gap(Box(running,"Card",15),0,12));RefreshSessions();
    }
    async void LaunchSet(){
        var results=new List<string>();Task<string> pending=null;
        foreach(string item in options.LaunchSet.ToArray()){
            try{
                if(item=="DSH Web")pending=StartService(dsh);
                else results.Add(StartCli(item=="Codex"?(ClientAdapter)codex:item=="Antigravity"?(ClientAdapter)agy:dsh,false));
            }catch(Exception e){results.Add(item+" · "+(e is Notice?e.Message:"启动失败"));}
        }
        if(pending!=null){
            Say(String.Join("    ",results)+"   正在等待 DSH Web…");
            try{results.Add(await pending);}catch(Exception e){results.Add("DSH Web · "+(e is Notice?e.Message:"启动失败"));}
        }
        Say(results.Count==0?"请勾选要启动的客户端。":String.Join("    ",results));
    }
    Button Choice(string[] labels,int index,Action<int> change){
        var button=Btn(labels[index]+"  ▾",delegate{});button.Height=39;button.Padding=new Thickness(5,0,5,0);
        button.Click+=delegate{
            var menu=new ContextMenu{MinWidth=button.ActualWidth};
            for(int i=0;i<labels.Length;i++){
                int n=i;var entry=new MenuItem{Header=labels[n],IsChecked=index==n};
                entry.Click+=delegate{Try(()=>{change(n);index=n;button.Content=labels[n]+"  ▾";});};menu.Items.Add(entry);
            }
            Popup(button,menu);
        };
        return button;
    }
    FrameworkElement ProxyPanel(Profile p){
        bool global=p==null;
        string mode=global?options.Proxy:p.Proxy;
        var input=new TextBox{Text=global?options.ProxyUrl:p.ProxyUrl,IsEnabled=mode=="custom"};
        string[] labels=global?NetworkPolicy.Names:new[]{"跟随全局"}.Concat(NetworkPolicy.Names).ToArray();
        Action changed=delegate{
            if(global){pathsChanged=true;return;}
            p.Proxy=mode;p.ProxyUrl=mode=="custom"?input.Text.Trim():"";dirty=true;
        };
        input.TextChanged+=delegate{changed();};
        var choose=Choice(labels,Array.IndexOf(NetworkPolicy.Modes,mode)+(global?0:1),n=>{
            mode=!global&&n==0?"":NetworkPolicy.Modes[n-(global?0:1)];input.IsEnabled=mode=="custom";changed();
        });
        var controls=Columns(Input(global?"全局代理":"代理策略",choose),Input("代理地址（不含账号密码）",input),0.65);
        if(!global)return controls;
        return Pair(controls,Gap(Btn("应用代理",delegate{
            string url=mode=="custom"?input.Text.Trim():"";
            NetworkPolicy.Validate(mode,url,false);options.Proxy=mode;options.ProxyUrl=url;Persist();Say("已保存全局代理。");
        }),10,23));
    }
    UIElement PathField(ClientAdapter a,bool desktop){
        string id=a.Kind+(desktop?".desktop":".cli");
        var path=new TextBox{Text=options.Override(a.Kind,desktop),ToolTip="留空恢复自动检测"};
        path.TextChanged+=delegate{pathsChanged=true;};
        var select=Btn("浏览",delegate{
            var dialog=new OpenFileDialog{Filter=a==dsh&&!desktop?"DeepSeek Harness|*.exe;dsh.cmd":"程序|*.exe"};
            if(dialog.ShowDialog(this)==true)path.Text=dialog.FileName;
        },"flat");
        var save=Btn("应用",delegate{
            string file=path.Text.Trim().Trim('"');
            if(file!=""){
                if(!Path.IsPathRooted(file)||!File.Exists(file))throw new Notice("请输入存在的绝对路径。");
                file=Path.GetFullPath(file);
                string exe=a==dsh&&!desktop?DshAdapter.Resolve(file):file;
                if(!File.Exists(exe)||!exe.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))throw new Notice("请选择有效的程序。");
                if(a!=dsh&&!Publisher.Signed(exe,a.Kind))throw new Notice("请使用官方签名的程序。");
                if(a==dsh&&MessageBox.Show(this,"确认信任此安装目录及其 CLI 脚本？\n"+exe+"\n"+(Publisher.Signed(exe,a.Kind)?"签名有效":"未通过 DeepSeek 签名验证，将允许此路径执行并读取所选供应商密钥。"),"确认自定义程序",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            }
            if(scanning)throw new Notice("请等待本次检测完成。");
            options.Paths[id]=file;Persist();a.Info=new Installation();pathsChanged=false;Scan();Say("已保存路径，正在重新检测。");
        });
        return Pair(path,Row(select,Btn("清除",()=>path.Clear(),"flat"),save));
    }
    void EnvironmentPage(){
        pathsChanged=false;
        Header("本机环境","程序路径留空时自动检测。清除后点击应用。",Btn("重新检测",delegate{pathsChanged=false;Scan();}));
        body.Children.Add(Gap(Box(ProxyPanel(null),"Card",15),0,0,0,12));
        foreach(var a in agents.Values){
            var info=a.Info;
            var buttons=Row(Btn("桌面原环境",()=>a.Desktop(cwd,false)));
            if(a==dsh)buttons.Children.Add(Gap(Btn("隔离桌面",()=>a.Desktop(cwd,true)),8));
            var panel=Col(Pair(Txt(a.Title+"   "+info.Version,17,"Ink",true),buttons));
            Detail(panel,info.Flags==""?"等待检测":info.Flags,info.Cli==""?"未检测到可用程序":info.Cli);
            if(a==codex)Detail(panel,"原配置只读  ·  "+origin+"  /  "+orig.Provider+"  ·  "+install.Extension,orig.Source+"\n当前隔离目录  "+codex.Store.Home(codex.Current));
            if(a==agy)Detail(panel,"桌面版独立使用原设置 · 终端与图形对话支持切换",agy.Settings);
            if(a==dsh)Detail(panel,"桌面默认值与插件（只读）",dsh.Defaults+"\nElectron 独占 desktop，隔离桌面只设 DSH_HOME，不注入密钥或覆盖插件。请先退出已开的桌面实例。");
            panel.Children.Add(Input(a==dsh?"CLI 入口  ·  DeepSeek Harness.exe 或 dsh.cmd":"CLI 程序",PathField(a,false)));
            panel.Children.Add(Gap(Input("桌面程序  ·  "+info.Desktop,PathField(a,true)),0,10));
            body.Children.Add(Gap(Box(panel,"Card",16),0,0,0,12));
        }
    }
}
}