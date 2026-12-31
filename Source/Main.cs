using System;
using System.IO;
using System.Collections.Generic;
using System.Windows.Controls.Primitives;
using System.Text;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Input;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Globalization;
using Forms=System.Windows.Forms;

[assembly:AssemblyTitle("AI Dev Switch")]
[assembly:AssemblyDescription("Codex / Antigravity / DSH 启动管理器")]
[assembly:AssemblyVersion("2.1.0.0")]
[assembly:AssemblyInformationalVersion("2.1.0")]

namespace CodexSwitch {
internal static class Program {
    [STAThread] public static void Main(){
        bool owned;
        using(var single=new Mutex(true,@"Local\CodexSwitch.LocalManager.v1",out owned)){
            if(!owned){MessageBox.Show("管理器已在运行，请双击系统托盘中的 AI Dev Switch。","AI Dev Switch");return;}
            try{
                var app=new Application();
                string origin;string dir=Platform.Original(out origin);
                bool portable;
                string root=Platform.DataRoot(Path.Combine(Platform.Local,"CodexSwitch"),Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"AIDevSwitchData"),out portable);
                var orig=MachineConfig.Inspect(Platform.OutsideManagedHome(dir,root,ref origin));
                var store=new Store(root,orig);
                var ui=new Shell(store,orig,origin,true);
                app.Run(ui);
            }catch(Exception e){MessageBox.Show(e is Notice?e.Message:"无法打开本地数据。请检查目录权限、当前 Windows 账号及文件完整性。未重置数据。","AI Dev Switch",MessageBoxButton.OK,MessageBoxImage.Warning);}
        }
    }
}
internal partial class Shell:Window {
    internal CodexAdapter codex;
    internal AntigravityAdapter agy;
    internal DshAdapter dsh;
    internal Dictionary<ClientKind,ClientAdapter> agents;
    ClientKind selected;
    ClientAdapter Client {get{return agents[selected];}}
    Store store {get{return Client.Store;}}
    string Product {get{return Client.Title;}}
    Preferences options;
    TextBox note;
    CheckBox native;
    string projectFile;
    internal void Switch(ClientKind kind){
        if(!Leave())return;
        selected=kind;Page=0;adding=false;Draw();
    }
    MachineConfig orig;
    string origin;
    internal Installation install {get{return codex.Info;}set{codex.Info=value;}}
    string cwd;
    StackPanel menu,body;
    TextBlock status,detected,credentialStatus;
    PasswordBox key;
    TextBox name,url,model,window;
    Forms.NotifyIcon tray;
    Profile editing;
    bool modified,adding;
    TextBlock indicator;
    bool dirty {
        get{return modified;}
        set{modified=value;if(indicator!=null)indicator.Text=value?"● 未保存":"";}
    }
    ScrollViewer scroller;
    string lastView;
    internal readonly HubSession hub=new HubSession(),web=new HubSession{Web=true};
    readonly ProcessTracker sessions=new ProcessTracker();
    readonly System.Windows.Threading.DispatcherTimer timer=new System.Windows.Threading.DispatcherTimer();
    internal int Page;
    internal Shell(Store s,MachineConfig m,string how,bool live,string previewDirectory=null){
        codex=new CodexAdapter(s);orig=m;origin=how;
        agy=new AntigravityAdapter(new Store(Path.Combine(s.Root,"Antigravity2"),m,ClientKind.agy));
        dsh=new DshAdapter(new Store(Path.Combine(s.Root,"Dsh"),m,ClientKind.dsh));
        agents=new ClientAdapter[]{codex,agy,dsh}.ToDictionary(x=>x.Kind);
        options=Preferences.Read(s.Root);
        foreach(var a in agents.Values)a.Store.Options=options;
        projectFile=Path.Combine(agy.Store.Root,"project.dat");
        if(live)Page=3;
        cwd=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if(Directory.Exists(Path.Combine(cwd,"Codex")))cwd=Path.Combine(cwd,"Codex");
        if(!live&&previewDirectory!=null)cwd=previewDirectory;
        if(live&&File.Exists(projectFile))try{
            string saved=Store.Utf.GetString(System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(projectFile),null,System.Security.Cryptography.DataProtectionScope.CurrentUser));
            if(Path.IsPathRooted(saved)&&Directory.Exists(saved))cwd=saved;
        }catch{}
        Title="AI Dev Switch 2.1";WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Width=Math.Min(1180,SystemParameters.WorkArea.Width-16);Height=Math.Min(832,SystemParameters.WorkArea.Height-16);
        MinWidth=805;MinHeight=520;FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");FontSize=14;
        UseLayoutRounding=true;TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        Resources=(ResourceDictionary)XamlReader.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"));
        Palette();Background=B("Canvas");
        Application.Current.Resources=Resources;
        AllowDrop=true;
        PreviewDragOver+=(o,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Effects=DragDropEffects.Copy;e.Handled=true;}};
        PreviewDrop+=(o,e)=>{
            var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(paths!=null&&paths.Length==1){e.Handled=true;Try(()=>SetDirectory(paths[0]));}
        };
        PreviewKeyDown+=(o,e)=>{
            if(Keyboard.Modifiers==ModifierKeys.Control){
                if(e.Key==Key.S&&Page==0)Try(Save);
                else if(e.Key==Key.Enter)Try(()=>Start(false));
                else if(e.Key>=Key.D1&&e.Key<=Key.D3)Switch((ClientKind)(e.Key-Key.D1));
                else return;
                e.Handled=true;
            }else if(e.Key==Key.Escape&&adding){Go(0);e.Handled=true;}
        };
        Closed+=delegate{timer.Stop();sessions.Dispose();hub.Stop();web.Stop();};
        if(live){
            tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),Visible=true};
            tray.DoubleClick+=delegate{RestoreWindow();};
            Closed+=delegate{tray.Visible=false;tray.Dispose();};
            timer.Interval=TimeSpan.FromSeconds(2);
            timer.Tick+=delegate{RefreshSessions();};timer.Start();
            Closing+=(o,e)=>{if(!Leave())e.Cancel=true;};
            Loaded+=delegate{Scan();};
            Activated+=delegate{RefreshLoginIndicator();};
        }
        Draw();
        Say("默认完全访问，工具可读写文件和执行程序。请仅使用可信项目和供应商。");
    }
    void Palette(){
        bool night=codex.Store.Data.Dark;
        string[] roles={"Canvas","Card","Ink","Sub","Line","Accent","Tint","Field","White","Warn","Brand","Muted"};
        string[] hex=night?new[]{"#111619","#192124","#EFF5F4","#A3B7B8","#324245","#79DCC1","#203E39","#121A1D","#0A3028","#FFBA90","#87DFCA","#243034"}:
           new[]{"#F4F7F8","#FFFFFF","#182932","#60717B","#DBE4E7","#106C5B","#E1F4ED","#F9FBFC","#FFFFFF","#B64B2A","#155E52","#EDF2F5"};
        for(int i=0;i<roles.Length;i++)Resources[roles[i]]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex[i]));
    }
    Brush B(string keyName){return (Brush)Resources[keyName];}
    TextBlock Txt(string t,double size=14,string brush="Ink",bool bold=false){
        return new TextBlock{Text=t,FontSize=size,Foreground=B(brush),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    }
    static T Gap<T>(T e,double l=0,double t=0,double r=0,double b=0)where T:FrameworkElement{e.Margin=new Thickness(l,t,r,b);return e;}
    static StackPanel Row(params UIElement[] items){var a=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};foreach(var i in items)a.Children.Add(i);return a;}
    static StackPanel Col(params UIElement[] items){var a=new StackPanel();foreach(var i in items)a.Children.Add(i);return a;}
    static DockPanel Pair(UIElement left,UIElement right){
        var d=new DockPanel();DockPanel.SetDock(right,Dock.Right);d.Children.Add(right);d.Children.Add(left);return d;
    }
    static Grid Columns(UIElement a,UIElement b,double ratio=1){
        var g=new Grid();g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(ratio,GridUnitType.Star)});
        g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(16)});
        g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        Grid.SetColumn(b,2);g.Children.Add(a);g.Children.Add(b);return g;
    }
    Border Box(UIElement e,string color="Card",int padding=20,int radius=12,bool line=true){
        return new Border{Child=e,Background=B(color),Padding=new Thickness(padding),CornerRadius=new CornerRadius(radius),
            BorderThickness=new Thickness(line?1:0),BorderBrush=B("Line")};
    }
    Button Btn(string title,Action action,string style=""){
        var a=new Button{Content=title,VerticalAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
        if(style=="main"){a.Background=a.BorderBrush=B("Accent");a.Foreground=B("White");a.FontWeight=FontWeights.SemiBold;}
        if(style=="flat"||style=="active"){a.Background=style=="flat"?Brushes.Transparent:B("Tint");a.BorderBrush=Brushes.Transparent;a.Foreground=B(style=="flat"?"Sub":"Accent");}
        a.Click+=delegate{Try(action);};return a;
    }
    void Try(Action a){
        try{a();}
        catch(Notice ex){Say(ex.Message,true);}
        catch(Exception){Say("操作未完成。请检查目录权限、文件占用和 Windows 用户加密状态。",true);}
    }
    void Say(string t,bool warn=false){status.Text=t;status.Foreground=B(warn?"Warn":"Sub");status.ToolTip=t;}
    bool Leave(){return !dirty||MessageBox.Show(this,"放弃尚未保存的修改？","AI Dev Switch",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;}
    void RestoreWindow(){Show();WindowState=WindowState.Normal;Activate();}
    Profile Active {get{return store.Data.Items.First(p=>p.Id==store.Data.Active);}}
    bool scanning;
    void Scan(){
        if(scanning)return;scanning=true;
        detected.Text="正在检测 CLI…";
        Task.Run(delegate{
            foreach(var a in agents.Values){
                var probe=Path.Combine(a.Store.Root,"probe");Store.Make(probe);a.Detect(probe);
            }
        }).ContinueWith(t=>Dispatcher.Invoke(new Action(delegate{
            scanning=false;
            detected.Text=Product+"   "+Client.Info.Version;
            if(!dirty&&!adding&&Page!=1)Draw();
            else if(Page==1&&!pathsChanged)Draw();
            if(t.IsFaulted)Say("检测未完成，请检查客户端路径和权限。",true);
        })));
    }
    void Go(int n){if(Leave()){Page=n;adding=false;Draw();}}
    internal void Choose(string id){
        if(!Leave())return;
        if(store.Data.Active!=id)store.Select(id);
        adding=false;Page=0;Draw();Say("已切换到 "+Active.Name+"。已运行的实例保持原配置。");
    }
    internal static string TrayText(string value){
        var b=new StringBuilder();
        var elements=StringInfo.GetTextElementEnumerator(value);
        while(elements.MoveNext()){
            string part=elements.GetTextElement();
            if(b.Length+part.Length>63)break;
            b.Append(part);
        }
        return b.ToString();
    }
    void Tray(){
        if(tray==null)return;
        tray.Text=TrayText("AI Dev Switch · "+Active.Name);
        var old=tray.ContextMenuStrip;
        var ctx=new Forms.ContextMenuStrip();
        ctx.Items.Add("打开 AI Dev Switch",null,delegate{RestoreWindow();});
        foreach(var a in agents.Values){
            var group=new Forms.ToolStripMenuItem(a.Title+"  /  "+a.Current.Name);
            group.DropDownItems.Add("启动终端",null,delegate{Try(()=>Say(StartCli(a,false)));});
            group.DropDownItems.Add(a==dsh?"打开 Web":"图形对话",null,delegate{RestoreWindow();Try(()=>Graphical(a));});
            group.DropDownItems.Add(new Forms.ToolStripSeparator());
            foreach(var p in a.Store.Data.Items){
                var item=new Forms.ToolStripMenuItem(p.Name){Checked=p.Id==a.Current.Id};
                item.Click+=delegate{RestoreWindow();Try(delegate{
                    if(!Leave())return;
                    a.Store.Select(p.Id);selected=a.Kind;Page=0;adding=false;Draw();
                });};
                group.DropDownItems.Add(item);
            }
            ctx.Items.Add(group);
        }
        ctx.Items.Add(new Forms.ToolStripSeparator());ctx.Items.Add("退出",null,delegate{RestoreWindow();Close();});
        tray.ContextMenuStrip=ctx;
        if(old!=null)Dispatcher.BeginInvoke(new Action(old.Dispose));
    }
    Button Nav(string symbol,string t,int n){
        var btn=Btn("",delegate{Go(n);},Page==n?"active":"flat");
        btn.HorizontalContentAlignment=HorizontalAlignment.Left;btn.Padding=new Thickness(14,10,6,10);
        btn.Content=Row(Gap(Glyph(symbol),0,0,13),Txt(t,14,Page==n?"Accent":"Ink",Page==n));
        return btn;
    }
    TextBlock Glyph(string s){var t=Txt(s,16,"Sub");t.FontFamily=new FontFamily("Segoe MDL2 Assets");return t;}
    internal void Draw(){
        string view=Page+"|"+selected+"|"+Active.Id+"|"+adding;
        double offset=lastView==view&&scroller!=null?scroller.VerticalOffset:0;lastView=view;
        if(key!=null)key.Clear();dirty=false;indicator=null;editing=null;
        if(!adding)draft=null;
        Palette();Background=B("Canvas");
        var root=new Grid{Background=B("Canvas")};Content=root;
        root.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(213)});
        root.ColumnDefinitions.Add(new ColumnDefinition());
        var side=new DockPanel{Background=B("Card")};root.Children.Add(side);
        var logo=Box(Txt("⇄",23,"White",true),"Accent",0,9,false);
        logo.Width=logo.Height=37;logo.HorizontalAlignment=HorizontalAlignment.Left;((TextBlock)logo.Child).TextAlignment=TextAlignment.Center;
        var brand=Gap(Row(logo,Gap(Txt("AI Dev Switch",20,"Ink",true),11)),21,25,0,25);
        DockPanel.SetDock(brand,Dock.Top);side.Children.Add(brand);
        var bottom=Gap(Col(Nav("\uE9D9","备份与回滚",2),Nav("\uE770","本机环境",1)),13,0,13,15);
        var theme=Btn(codex.Store.Data.Dark?"浅色模式":"深色模式",delegate{
            if(!Leave())return;codex.Store.SetTheme(!codex.Store.Data.Dark);Draw();
        },"flat");
        var hide=Btn("收至托盘",delegate{if(tray!=null)Hide();},"flat");
        theme.Padding=hide.Padding=new Thickness(7,8,7,8);
        bottom.Children.Add(Gap(Columns(theme,hide),0,5));
        detected=Gap(Txt(Product+"   "+Client.Info.Version,12,"Sub"),14,9);
        bottom.Children.Add(detected);DockPanel.SetDock(bottom,Dock.Bottom);side.Children.Add(bottom);
        menu=Gap(Col(),13,0,13,8);
        menu.Children.Add(Nav("\uE80F","启动首页",3));
        foreach(var agent in agents.Values){
            var toggle=Btn("",()=>Switch(agent.Kind),selected==agent.Kind&&Page==0?"active":"flat");
            toggle.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            toggle.Content=Pair(Txt(agent.Title,14,"Ink",selected==agent.Kind&&Page==0),Txt("●",11,agent.Info.Cli==""?"Sub":"Accent"));
            toggle.ToolTip=agent.Info.Version;
            menu.Children.Add(Gap(toggle,0,2));
        }
        menu.Children.Add(Gap(Txt(Product+"  /  供应商    "+store.Data.Items.Count,12,"Sub",true),12,17,0,10));
        foreach(var p in store.Data.Items){
            bool active=p.Id==store.Data.Active;
            string id=p.Id;
            var a=Btn("",delegate{Choose(id);},active&&!adding&&Page==0?"active":"flat");
            a.Padding=new Thickness(10,10,10,10);a.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var badge=Box(Txt(StringInfo.GetNextTextElement(p.Name).ToUpperInvariant(),15,"Accent",true),active?"Card":"Muted",0,8,false);
            badge.Width=badge.Height=33;((TextBlock)badge.Child).TextAlignment=TextAlignment.Center;
            var label=Gap(Col(Txt(Client==dsh&&p.Mode!="relay"?p.Name.Replace(" 官方"," "):p.Name,14,"Ink",true),Gap(Txt(p.Kind,12,"Sub"),0,3)),10);
            var d=new DockPanel();DockPanel.SetDock(badge,Dock.Left);d.Children.Add(badge);d.Children.Add(label);
            a.Content=Pair(d,Txt(active?"●":"",11,"Accent"));a.ToolTip=p.Name;
            menu.Children.Add(Gap(a,0,0,0,5));
        }
        menu.Children.Add(Gap(Btn("＋   添加中转站",delegate{if(Leave()){draft=null;adding=true;Page=0;Draw();}},adding?"active":""),0,6));
        side.Children.Add(new ScrollViewer{Content=menu,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var right=new DockPanel();Grid.SetColumn(right,1);root.Children.Add(right);
        status=Gap(Txt("默认完全访问  ·  仅在可信项目中运行，切换配置仅影响新启动的实例。",12,"Sub"),22,9,20,12);
        status.TextWrapping=TextWrapping.Wrap;DockPanel.SetDock(status,Dock.Bottom);right.Children.Add(status);
        body=Gap(Col(),22,19,22,12);
        scroller=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};right.Children.Add(scroller);
        scroller.ScrollToVerticalOffset(offset);
        if(Page==0)Editor();else if(Page==1)EnvironmentPage();else if(Page==2)History();else Dashboard();
        Tray();
    }
    void Header(string title,string sub,UIElement action){
        var t=Txt(title,26,"Ink",true);t.ToolTip=title;
        body.Children.Add(Gap(Pair(Col(t,Gap(Txt(sub,13,"Sub"),0,5)),action),0,0,0,16));
    }
    TextBox Field(string text,bool ro=false){
        var t=new TextBox{Text=text,IsReadOnly=ro,MaxLength=255,IsUndoEnabled=false};
        t.TextChanged+=delegate{dirty=true;};if(ro)t.Foreground=B("Sub");return t;
    }
    StackPanel Input(string caption,UIElement control){return Col(Gap(Txt(caption,13,"Sub"),0,0,0,6),control);}
    internal string RefreshLoginIndicator(){
        if(selected!=ClientKind.codex||Page!=0||adding||credentialStatus==null||editing==null||editing.Mode!="chat")return "";
        bool present=File.Exists(Path.Combine(store.Home(editing),"auth.json"));
        credentialStatus.Text=present?"●  已有认证文件 · 请确认凭据库登录":"●  待登录或已使用系统凭据库";
        return credentialStatus.Text;
    }
    void Detail(StackPanel parent,string label,string text){
        var value=Txt(text,14);value.TextWrapping=TextWrapping.Wrap;value.ToolTip=text;
        parent.Children.Add(Gap(Col(Txt(label,12,"Sub"),Gap(value,0,4)),0,0,0,15));
    }
    void History(){
        string[] files=store.Backups();
        Header(Product+" 备份与回滚","恢复供应商列表、参数、密钥引用与当前选择。",Btn("回滚上一版",delegate{
            if(files.Length==0)throw new Notice("暂无可用备份。");Rollback(files[0]);}));
        if(files.Length==0)body.Children.Add(Box(Txt("首次修改后会在此生成带时间戳的快照。",14,"Sub")));
        for(int i=0;i<files.Length;i++){
            string f=files[i];DateTime dt;
            if(Path.GetFileName(f).Length<23||!DateTime.TryParseExact(Path.GetFileName(f).Substring(0,23),"yyyyMMdd-HHmmss-fffffff",CultureInfo.InvariantCulture,DateTimeStyles.None,out dt))continue;
            body.Children.Add(Gap(Box(Pair(Col(Txt(dt.ToString("yyyy-MM-dd    HH:mm:ss.fff"),15,"Ink",true),Gap(Txt(i==0?"上一版":"本地加密快照",12,"Sub"),0,3)),
                Btn("恢复",delegate{Rollback(f);})),"Card",15),0,0,0,10));
        }
    }
    void Rollback(string f){
        Client.Restore(f);adding=false;Page=0;Draw();Say("配置已恢复。回滚前的状态也已备份，原历史与账号文件未改变。");
    }
}
}
