using System;
using System.IO;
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

[assembly:AssemblyTitle("Codex Switch")]
[assembly:AssemblyDescription("Codex 本地供应商配置管理器")]
[assembly:AssemblyVersion("1.0.1.0")]
[assembly:AssemblyInformationalVersion("1.0.1-preview.1")]

namespace CodexSwitch {
internal static class Program {
    [STAThread] public static void Main(){
        bool owned;
        using(var single=new Mutex(true,@"Local\CodexSwitch.LocalManager.v1",out owned)){
            if(!owned){MessageBox.Show("管理器已在运行，请双击系统托盘中的 Codex Switch。","Codex Switch");return;}
            try{
                var app=new Application();
                string origin;string dir=Platform.Original(out origin);
                var orig=MachineConfig.Inspect(dir);
                var store=new Store(Path.Combine(Platform.Local,"CodexSwitch"),orig);
                var ui=new Shell(store,orig,origin,true);
                app.Run(ui);
            }catch(Exception e){MessageBox.Show(e is Notice?e.Message:"无法打开本地数据。请检查目录权限、当前 Windows 账号及文件完整性。未重置数据。","Codex Switch",MessageBoxButton.OK,MessageBoxImage.Warning);}
        }
    }
}
internal class Shell:Window {
    Store store;
    MachineConfig orig;
    string origin;
    internal Installation install=new Installation();
    string cwd;
    StackPanel menu,body;
    TextBlock status,detected,credentialStatus;
    PasswordBox key;
    TextBox name,url,model,window;
    Button level;
    int selectedLevel;
    Forms.NotifyIcon tray;
    Profile editing;
    bool dirty,adding;
    internal int Page;
    internal Shell(Store s,MachineConfig m,string how,bool live,string previewDirectory=null){
        store=s;orig=m;origin=how;
        cwd=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if(Directory.Exists(Path.Combine(cwd,"Codex")))cwd=Path.Combine(cwd,"Codex");
        if(!live&&previewDirectory!=null)cwd=previewDirectory;
        Title="Codex Switch";WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Width=Math.Min(1060,SystemParameters.WorkArea.Width-16);Height=Math.Min(784,SystemParameters.WorkArea.Height-16);
        MinWidth=805;MinHeight=520;FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");FontSize=14;
        UseLayoutRounding=true;TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        Resources=(ResourceDictionary)XamlReader.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"));
        Palette();Background=B("Canvas");
        if(live){
            tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),Visible=true};
            tray.DoubleClick+=delegate{RestoreWindow();};
            Closed+=delegate{tray.Visible=false;tray.Dispose();};
            Closing+=(o,e)=>{if(!Leave())e.Cancel=true;};
            Loaded+=delegate{Scan();};
            Activated+=delegate{RefreshLoginIndicator();};
        }
        Draw();
        Say("已隔离原环境。切换仅影响此处新开的 CLI 窗口。");
    }
    void Palette(){
        bool night=store.Data.Dark;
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
        var a=new Button{Content=title,HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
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
    bool Leave(){return !dirty||MessageBox.Show(this,"放弃尚未保存的修改？","Codex Switch",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;}
    void RestoreWindow(){Show();WindowState=WindowState.Normal;Activate();}
    Profile Active {get{return store.Data.Items.First(p=>p.Id==store.Data.Active);}}
    void Scan(){
        detected.Text="正在检测 CLI…";
        var found=new Installation();
        Task.Run(delegate{
            string probe=Path.Combine(store.Root,"probe");Store.Make(probe);found.Detect(probe);
        }).ContinueWith(t=>Dispatcher.Invoke(new Action(delegate{
            install=found;detected.Text="CLI   "+found.Version;
            if(Page==1)Draw();
            if(found.Cli=="")Say("没有找到签名验证通过的 Codex CLI，请检查安装。",true);
        })));
    }
    void Go(int n){if(Leave()){Page=n;adding=false;Draw();}}
    internal void Choose(string id){
        if(!Leave())return;
        if(store.Data.Active!=id)store.Select(id);
        adding=false;Page=0;Draw();Say("已切换到 "+Active.Name+"。已运行的实例保持原配置。");
    }
    void Tray(){
        if(tray==null)return;
        tray.Text="Codex Switch · "+Active.Name;
        var old=tray.ContextMenuStrip;
        var ctx=new Forms.ContextMenuStrip();
        ctx.Items.Add("打开 Codex Switch",null,delegate{RestoreWindow();});
        ctx.Items.Add("启动当前 CLI",null,delegate{RestoreWindow();Try(delegate{Start(false);});});
        ctx.Items.Add(new Forms.ToolStripSeparator());
        foreach(var p in store.Data.Items){
            var id=p.Id;
            var item=new Forms.ToolStripMenuItem(p.Name){Checked=id==store.Data.Active};
            item.Click+=delegate{if(dirty)RestoreWindow();Try(delegate{Choose(id);});};ctx.Items.Add(item);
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
        if(key!=null)key.Clear();dirty=false;
        Palette();Background=B("Canvas");
        var root=new Grid{Background=B("Canvas")};Content=root;
        root.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(238)});
        root.ColumnDefinitions.Add(new ColumnDefinition());
        var side=new DockPanel{Background=B("Card")};root.Children.Add(side);
        var logo=Box(Txt("⇄",23,"White",true),"Accent",0,9,false);
        logo.Width=logo.Height=37;logo.HorizontalAlignment=HorizontalAlignment.Left;((TextBlock)logo.Child).TextAlignment=TextAlignment.Center;
        var brand=Gap(Row(logo,Gap(Txt("Codex Switch",20,"Ink",true),11)),21,25,0,25);
        DockPanel.SetDock(brand,Dock.Top);side.Children.Add(brand);
        var bottom=Gap(Col(Nav("\uE9D9","备份与回滚",2),Nav("\uE770","本机环境",1)),13,0,13,15);
        var theme=Btn(store.Data.Dark?"浅色模式":"深色模式",delegate{
            if(!Leave())return;var c=store.Clone();c.Dark=!c.Dark;
            store.SetTheme(c.Dark);Draw();
        },"flat");
        var hide=Btn("收至托盘",delegate{if(tray!=null)Hide();},"flat");
        theme.Padding=hide.Padding=new Thickness(7,8,7,8);
        bottom.Children.Add(Gap(Columns(theme,hide),0,5));
        detected=Gap(Txt("CLI   "+install.Version,12,"Sub"),14,9);
        bottom.Children.Add(detected);DockPanel.SetDock(bottom,Dock.Bottom);side.Children.Add(bottom);
        menu=Gap(Col(),13,0,13,8);
        menu.Children.Add(Gap(Txt("供应商    "+store.Data.Items.Count,12,"Sub",true),12,0,0,10));
        foreach(var p in store.Data.Items){
            bool active=p.Id==store.Data.Active;
            string id=p.Id;
            var a=Btn("",delegate{Choose(id);},active&&!adding&&Page==0?"active":"flat");
            a.Padding=new Thickness(10,10,10,10);a.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var badge=Box(Txt(p.Mode=="chat"?"C":p.Mode=="api"?"O":p.Name.Substring(0,1).ToUpperInvariant(),15,"Accent",true),active?"Card":"Muted",0,8,false);
            badge.Width=badge.Height=33;((TextBlock)badge.Child).TextAlignment=TextAlignment.Center;
            var label=Gap(Col(Txt(p.Name,14,"Ink",true),Gap(Txt(p.Kind,12,"Sub"),0,3)),10);
            var d=new DockPanel();DockPanel.SetDock(badge,Dock.Left);d.Children.Add(badge);d.Children.Add(label);
            a.Content=Pair(d,Txt(active?"●":"",11,"Accent"));a.ToolTip=p.Name;
            menu.Children.Add(Gap(a,0,0,0,5));
        }
        menu.Children.Add(Gap(Btn("＋   添加中转站",delegate{if(Leave()){adding=true;Page=0;Draw();}},adding?"active":""),0,6));
        side.Children.Add(new ScrollViewer{Content=menu,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var right=new DockPanel();Grid.SetColumn(right,1);root.Children.Add(right);
        status=Gap(Txt("原配置只读  ·  "+orig.Provider+"    /    "+origin,13,"Sub"),30,10,25,16);
        status.TextWrapping=TextWrapping.Wrap;DockPanel.SetDock(status,Dock.Bottom);right.Children.Add(status);
        body=Gap(Col(),30,24,30,0);right.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        if(Page==0)Editor();else if(Page==1)EnvironmentPage();else History();
        Tray();
    }
    void Header(string title,string sub,UIElement action){
        var t=Txt(title,26,"Ink",true);t.ToolTip=title;
        body.Children.Add(Gap(Pair(Col(t,Gap(Txt(sub,13,"Sub"),0,5)),action),0,0,0,20));
    }
    TextBox Field(string text,bool ro=false){
        var t=new TextBox{Text=text,IsReadOnly=ro,MaxLength=255,IsUndoEnabled=false};
        t.TextChanged+=delegate{dirty=true;};if(ro)t.Foreground=B("Sub");return t;
    }
    StackPanel Input(string caption,UIElement control){return Col(Gap(Txt(caption,13,"Sub"),0,0,0,6),control);}
    internal void Editor(){
        editing=adding?new Profile{Mode="relay",Name=""}:Active.Copy();
        var p=editing;bool chat=p.Mode=="chat";
        var primary=adding?Btn("取消",delegate{Go(0);}):Btn("▷   启动 Codex",delegate{Start(false);},"main");
        primary.Padding=new Thickness(20,11,20,11);
        Header(adding?"添加中转站":p.Name,adding?"使用独立的配置、密钥和历史。":"当前供应商   /   "+p.Kind+"    ·    独立 CODEX_HOME",primary);
        var state=chat?(File.Exists(Path.Combine(store.Home(p),"auth.json"))?"已有认证文件":"待登录"):store.HasKey(p)?"密钥已保存":"待配置密钥";
        credentialStatus=Txt("●  "+state,13,"Accent",true);
        var fields=Col(Pair(Txt("连接设置",17,"Ink",true),credentialStatus));
        name=Field(p.Name,p.Mode!="relay");url=Field(p.Url,p.Mode!="relay");key=new PasswordBox{MaxLength=4096};
        key.PasswordChanged+=delegate{dirty=true;};
        if(chat){
            fields.Children.Add(Gap(Pair(Col(Txt("ChatGPT 官方登录",15,"Ink",true),Gap(Txt("通过 Codex 和浏览器完成授权，不在此输入账号密码。",13,"Sub"),0,6)),
                Btn("登录 ChatGPT",delegate{Start(true);})),0,20,0,12));
        }else{
            fields.Children.Add(Gap(Columns(Input("显示名称",name),Input("Base URL  ·  Responses 接口",url),0.58),0,14));
            fields.Children.Add(Gap(Input(store.HasKey(p)?"API Key  ·  留空保留已保存的密钥":"API Key  ·  仅填写该供应商的专用密钥",key),0,12));
            fields.Children.Add(Gap(Txt(p.Mode=="api"?"官方地址已锁定。密钥由 Windows 为当前用户加密。":"仅使用 HTTPS。不会复制原认证命令或官方凭据。",12,"Sub"),0,6));
        }
        fields.Children.Add(Gap(new Border{Height=1,Background=B("Line")},0,17,0,15));
        fields.Children.Add(Pair(Txt("模型参数",16,"Ink",true),Txt("留空使用默认值",12,"Sub")));
        model=Field(p.Model);window=Field(p.Window==0?"":p.Window.ToString());
        selectedLevel=Array.IndexOf(Profile.Levels,p.Effort);
        level=Btn("",LevelMenu);level.Height=39;level.Background=B("Field");level.Padding=new Thickness(10,0,10,0);LevelText();
        fields.Children.Add(Gap(Columns(Input("模型名称",model),Columns(Input("推理强度",level),Input("上下文窗口",window)),0.78),0,13));
        var test=Btn("校验配置",delegate{Profile draft=ReadFields();draft.Check();if(!adding)store.Verify(Active,null);
            Say("配置字段与结构有效。未向供应商发送请求，也未校验额度。");},"flat");
        var tools=Row(test);
        if(!adding&&p.Mode=="relay")tools.Children.Add(Btn("移出列表",delegate{
            if(MessageBox.Show(this,"移出此中转站？可从备份恢复。隔离目录、历史和加密密钥将保留。","Codex Switch",MessageBoxButton.YesNo)==MessageBoxResult.Yes){
                store.RemoveRelay(p.Id);Draw();Say("已移出列表，可从备份恢复。");
            }
        },"flat"));
        fields.Children.Add(Gap(Pair(tools,Btn(adding?"保存并切换":"保存配置",Save,"main")),0,19));
        test.HorizontalAlignment=HorizontalAlignment.Left;
        body.Children.Add(Box(fields));
        var choose=Btn("选择目录",Folder);
        var path=Gap(Txt(cwd,13,"Sub"),0,5);path.ToolTip=cwd;
        body.Children.Add(Gap(Box(Pair(Col(Txt("CLI 工作目录",14,"Ink",true),path),choose),"Card",17),0,14));
    }
    void Folder(){
        using(var d=new Forms.FolderBrowserDialog{SelectedPath=cwd,Description="选择新启动 CLI 的项目目录"}){
            if(d.ShowDialog()!=Forms.DialogResult.OK)return;
            Platform.CheckFolder(d.SelectedPath);
            if(!Leave())return;cwd=d.SelectedPath;Draw();
        }
    }
    void LevelText(){level.Content=(selectedLevel==0?"默认":Profile.Levels[selectedLevel])+"   ▾";}
    void LevelMenu(){
        var m=new ContextMenu{Background=B("Card"),Foreground=B("Ink"),MinWidth=level.ActualWidth};
        for(int i=0;i<Profile.Levels.Length;i++){
            int n=i;var x=new MenuItem{Header=i==0?"默认":Profile.Levels[i],IsChecked=i==selectedLevel,Background=B("Card"),Foreground=B("Ink")};
            x.Click+=delegate{selectedLevel=n;LevelText();dirty=true;};m.Items.Add(x);
        }
        m.PlacementTarget=level;m.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;m.IsOpen=true;
    }
    Profile ReadFields(){
        Profile p=editing.Copy();p.Name=name.Text.Trim();p.Url=url.Text.Trim();p.Model=model.Text.Trim();p.Effort=Profile.Levels[selectedLevel];
        if(window.Text.Trim()=="")p.Window=0;
        else if(!long.TryParse(window.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out p.Window)||p.Window<1)
            throw new Notice("上下文窗口请填写正整数，或留空。");
        p.Check();return p;
    }
    void Save(){
        var p=ReadFields();store.Save(p,key.Password);
        adding=false;Draw();Say("已保存并自动备份上一版。新窗口将使用最新配置。");
    }
    internal string RefreshLoginIndicator(){
        if(Page!=0||adding||credentialStatus==null||editing==null||editing.Mode!="chat")return "";
        bool present=File.Exists(Path.Combine(store.Home(editing),"auth.json"));
        credentialStatus.Text=present?"●  已有认证文件":"●  待登录";
        return credentialStatus.Text;
    }
    void Start(bool login){
        if(dirty||adding)throw new Notice("请先保存当前编辑，再启动。");
        var p=Active;int id=Launch.Start(install,store,p,cwd,login);
        Say(login?"已打开官方登录窗口，按提示完成授权后再启动。":"已创建 "+p.Name+" 的 CLI 窗口  ·  PID "+id+"。再次点击可并行启动。");
    }
    void Detail(StackPanel parent,string label,string text){
        var value=Txt(text,14);value.TextWrapping=TextWrapping.Wrap;value.ToolTip=text;
        parent.Children.Add(Gap(Col(Txt(label,12,"Sub"),Gap(value,0,4)),0,0,0,15));
    }
    void EnvironmentPage(){
        Header("本机环境","安装检测与隔离范围",Btn("重新检测",Scan));
        var s=Col();Detail(s,"Codex CLI  /  "+install.Version,install.Cli==""?"未找到通过签名验证的 CLI":install.Cli);
        Detail(s,"检测到的 CLI 选项",install.Flags==""?"等待检测":install.Flags);
        Detail(s,"桌面客户端  /  "+(install.Desktop==""?"未检测到":install.Desktop),"从系统入口打开原环境。无法保证隔离切换或多开。");
        Detail(s,"IDE 扩展  /  "+install.Extension,"仅检查 VS Code、Insiders、Cursor 和 Windsurf 常用安装目录。");
        var desktop=Btn("打开桌面版（原环境）",delegate{Launch.Desktop(install);});desktop.HorizontalAlignment=HorizontalAlignment.Left;
        s.Children.Add(desktop);body.Children.Add(Box(s));
        var info=Col();Detail(info,"原 CODEX_HOME  /  "+origin+"  /  "+orig.Provider,orig.Source+(orig.HasConfig?"":"  ·  文件未找到"));
        Detail(info,"当前隔离目录  /  "+Active.Name,store.Home(Active));
        info.Children.Add(Txt("原会话、MCP、Skills 和插件仍保留在原目录。",13,"Accent"));
        body.Children.Add(Gap(Box(info),0,14));
    }
    void History(){
        string[] files=store.Backups();
        Header("备份与回滚","恢复供应商列表、参数、密钥引用与当前选择。",Btn("回滚上一版",delegate{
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
        store.Undo(f);adding=false;Page=0;Draw();Say("配置已恢复。回滚前的状态也已备份，原历史与账号文件未改变。");
    }
}
}
