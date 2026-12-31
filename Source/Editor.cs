using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace CodexSwitch {
internal partial class Shell {
    Profile draft;
    Button fetch,effort;
    ModelList variants;
    TextBox provider;
    internal void Editor(){
        editing=adding?(draft??new Profile{Mode="relay",Name="",Agent=selected,Provider=Client==dsh?"relay":""}).Copy():Active.Copy();
        var p=editing;
        bool chat=p.Mode=="chat";
        indicator=Txt("",13,"Warn",true);
        var actions=Row(indicator);
        if(adding)actions.Children.Add(Btn("取消",()=>Go(0)));
        else{
            actions.Children.Add(Gap(Btn("终端",()=>Start(false)),8,0,8));
            actions.Children.Add(Btn(Client==dsh?"打开 Web":"图形对话",()=>Graphical(Client),"main"));
        }
        Header(adding?"添加中转站":p.Name,Product+"   /   "+p.Kind+"    ·    "+(Client==agy?"独立会话":Client==dsh?"独立 DSH_HOME":"独立 CODEX_HOME"),actions);
        var state=chat?"由客户端授权":store.HasKey(p)?"密钥已保存":"待配置密钥";
        credentialStatus=Txt("●  "+state,13,"Accent",true);
        RefreshLoginIndicator();
        var fields=Col(Pair(Txt("连接设置",17,"Ink",true),credentialStatus));
        if(Client==codex&&p.Mode=="relay"&&!store.HasKey(p)&&String.Equals(orig.Provider,p.Name,StringComparison.OrdinalIgnoreCase)){
            var original=Txt("原桌面使用自己的认证与模型。隔离对话需单独保存专用密钥。",13,"Sub");original.TextWrapping=TextWrapping.Wrap;
            fields.Children.Add(Gap(Pair(original,Btn("打开原桌面",()=>codex.Desktop(cwd,false))),0,9));
        }
        name=Field(p.Name,p.Mode!="relay");url=Field(p.Url,p.Mode!="relay");key=new PasswordBox{MaxLength=4096};
        key.PasswordChanged+=delegate{dirty=true;};
        if(chat){
            string text=Client==dsh?"通过隔离的 Web 或终端登录 DeepSeek。":Client==agy?"通过 agy 登录 Google。":"通过 Codex 和浏览器授权。";
            fields.Children.Add(Gap(Pair(Txt(text,13,"Sub"),Btn(Client==dsh?"打开 Web":"登录账号",delegate{if(Client==dsh)OpenService(dsh);else Start(true);})),0,10));
        }else{
            fields.Children.Add(Gap(Columns(Input("显示名称",name),Input(Client==agy?"Gemini Native 根地址":Client==dsh?"Base URL":"Responses API 根地址",url),0.6),0,10));
            var plain=new TextBox{Visibility=Visibility.Collapsed,IsReadOnly=true,IsUndoEnabled=false,Focusable=false};
            var layers=new Grid();layers.Children.Add(key);layers.Children.Add(plain);
            var reveal=Btn("显示",delegate{});
            reveal.Click+=delegate{
                bool show=plain.Visibility!=Visibility.Visible;
                plain.Text=show?key.Password:"";plain.Visibility=show?Visibility.Visible:Visibility.Collapsed;
                key.Visibility=show?Visibility.Hidden:Visibility.Visible;reveal.Content=show?"隐藏":"显示";
            };
            fields.Children.Add(Gap(Input(store.HasKey(p)?"API Key  ·  留空保留已保存的密钥":"API Key  ·  仅填写该供应商的专用密钥",Pair(layers,Gap(reveal,8))),0,10));
            if(p.Mode=="relay"){
                note=Field(p.Note);note.MaxLength=160;
                fields.Children.Add(Gap(Input("备注  ·  选填，勿填密钥",note),0,9));
                if(Client==dsh){
                    provider=Field(p.Provider);
                    fields.Children.Add(Gap(Columns(Input("Provider ID",provider),Input("接口协议",Choice(DshAdapter.Protocols,Array.IndexOf(DshAdapter.Protocols,p.Protocol),n=>{p.Protocol=DshAdapter.Protocols[n];dirty=true;}))),0,9));
                }
                native=new CheckBox{Content=Client==agy?"确认支持 Gemini Native 接口":Client==codex?"确认支持 Responses API":"确认中转站支持所选接口协议",IsChecked=!adding};
                native.Click+=delegate{dirty=true;};url.TextChanged+=delegate{native.IsChecked=false;};
                fields.Children.Add(Gap(native,0,10));
            }
        }
        fields.Children.Add(Gap(new Border{Height=1,Background=B("Line")},0,14,0,12));
        model=Field(p.Model);window=Field(p.Window==0?"":p.Window.ToString());
        variants=null;
        effort=Btn("",ShowEfforts);effort.Height=39;
        UpdateEffort();
        model.TextChanged+=delegate{if(Client==agy)p.Effort="";UpdateEffort();};
        fetch=Btn("获取模型",FetchModels);fetch.IsEnabled=!adding;fetch.Height=39;
        var modelField=Input(Client==dsh?"模型 ID（必填）":"模型 ID（可手填）",Pair(model,Gap(fetch,7)));
        UIElement right=Input("推理等级",effort);
        if((Client.Capabilities&Features.Context)!=0)right=Columns(right,Input("上下文窗口",window));
        fields.Children.Add(Gap(Columns(modelField,right,Client==codex?1.15:2.1),0,0));
        if(Client==codex){
            var permission=Choice(new[]{"完全访问","工作区写入"},p.Workspace?1:0,n=>{p.Workspace=n==1;dirty=true;});
            fields.Children.Add(Gap(Columns(Input("权限模式",permission),ProxyPanel(p),0.45),0,10));
        }else fields.Children.Add(Gap(ProxyPanel(p),0,10));
        var tools=new WrapPanel();
        tools.Children.Add(Btn("校验配置",delegate{
            var current=ReadFields();current.Check();
            if(Client==agy)AntigravityAdapter.InspectSettings(agy.Settings,current.Mode=="chat");
            else if(Client==codex&&!adding)store.Verify(Active,null);
            Say("配置结构有效，未发送请求。");
        },"flat"));
        if(!adding&&(!chat||Client==dsh))tools.Children.Add(Btn("测试连通性",Connectivity,"flat"));
        if(!adding&&Client==codex)tools.Children.Add(Btn("备份并重建",delegate{
            if(dirty)throw new Notice("请先取消修改。");
            if(MessageBox.Show(this,"将加密备份隔离目录中的 config.toml，并从已保存的配置重建。外部追加项也会移除。","重建托管配置",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes){
                store.Rebuild(Active);Say("已备份并重建托管配置。");
            }
        },"flat"));
        foreach(Button b in tools.Children)b.Padding=new Thickness(9,8,9,8);
        fields.Children.Add(Gap(Pair(tools,Btn(adding?"保存并切换":"保存配置",Save,"main")),0,15));
        body.Children.Add(Box(fields,"Card",16));
        if(!adding&&(Client.Capabilities&Features.Web)!=0)body.Children.Add(Gap(WebPanel(p),0,12));
        var more=new WrapPanel();
        more.Children.Add(Btn("导入 JSON",Import,"flat"));
        if(!adding){
            more.Children.Add(Btn("脱敏导出",Export,"flat"));
            if(p.Mode=="relay"){
                more.Children.Add(Btn("复制中转站",delegate{if(Leave())NewRelay(p);},"flat"));
                more.Children.Add(Btn("移出列表",delegate{
                    if(MessageBox.Show(this,"移出此中转站？隔离目录、历史和加密密钥将保留。","AI Dev Switch",MessageBoxButton.YesNo)==MessageBoxResult.Yes){
                        store.RemoveRelay(p.Id);Draw();Say("已移出列表，可从备份恢复。");
                    }
                },"flat"));
            }
        }
        body.Children.Add(Gap(more,0,7));body.Children.Add(Gap(Workspace(),0,8));
    }
    FrameworkElement WebPanel(Profile p){
        bool deep=Client==dsh;
        var service=Service(Client);
        var port=new TextBox{Text=(deep?options.WebPort:options.HubPort).ToString(),MaxLength=5,Width=74};
        var open=Btn(deep?"DSH Web":"打开 Hub",delegate{
            int number;
            if(!int.TryParse(port.Text,out number)||number<1||number>65535)throw new Notice("请输入有效端口。");
            if(deep)options.WebPort=number;else options.HubPort=number;
            Persist();OpenService(Client);
        });
        open.IsEnabled=deep||p.Mode=="chat";
        var stop=Btn("停止",delegate{service.Stop();Say("已停止此客户端的托管服务。");},"flat");
        string help=deep?"Web 使用隔离目录与模型补丁。修改后请先停止再启动。":p.Mode=="chat"?"Hub 仅用 Google 账号，模型与权限由网页管理。":"Hub 只支持 Google 账号。中转站可用上方的图形对话或终端。";
        var text=Txt(help,12,"Sub");text.TextWrapping=TextWrapping.Wrap;
        return Box(Pair(text,Row(Gap(port,10,0,6),open,stop)),"Card",14);
    }
    void UpdateEffort(){effort.Content=(editing.Effort==""?"默认":editing.Effort)+"   ▾";}
    void ShowEfforts(){
        var menu=new ContextMenu();
        var levels=Client==dsh?DshAdapter.Efforts:Client==agy?(variants==null?ModelList.Order:variants.Choices(model.Text.Trim())):Profile.Levels;
        foreach(string value in levels){
            var item=new MenuItem{Header=value==""?"默认":value,IsChecked=editing.Effort==value};
            item.Click+=delegate{editing.Effort=value;dirty=true;UpdateEffort();};menu.Items.Add(item);
        }
        Popup(effort,menu);
    }
    internal static string[] Bundled(Installation info,string dir){
        if(!Publisher.OpenAI(info.Cli))throw new Notice("请先检测 Codex CLI。");
        int code;
        string json=Platform.RunReadOnly(info.Cli,"debug models --bundled",dir,dir,out code);
        return code==0?Endpoint.Parse(json,""):new string[0];
    }
    void RequireSaved(){
        if(adding||key.Password.Length>0||url.Text.Trim()!=Active.Url||editing.Proxy!=Active.Proxy||editing.ProxyUrl!=Active.ProxyUrl)
            throw new Notice("请先保存地址、代理和密钥。");
    }
    Task<Tuple<string[],string>> CodexModels(Profile snapshot){
        return Task.Run(delegate{
            if(snapshot.Mode!="chat"){
                try{
                    var ids=Endpoint.Get(codex.Store,snapshot,true).Models;
                    if(ids.Length>0)return Tuple.Create(ids,"供应商 /models");
                }catch(Exception){/* Fall back to the signed CLI catalog, explicitly marked below. */}
            }
            string root=Path.Combine(codex.Store.Root,"probe");Store.Make(root);
            return Tuple.Create(Bundled(codex.Info,root),"CLI 内置候选，未验证供应商支持");
        });
    }
    async void FetchModels(){
        var p=editing;var a=Client;var target=fetch;string dir=cwd;
        try{
            RequireSaved();target.IsEnabled=false;target.Content="获取中…";
            var snapshot=Active.Copy();
            string source="供应商";string[] ids=new string[0];
            ModelList found=null;
            if(a==agy){
                found=await Task.Run(()=>agy.Query(snapshot,dir));ids=found.Map.Keys.ToArray();source="agy models";
            }else if(a==codex){
                var list=await CodexModels(snapshot);
                ids=list.Item1;source=list.Item2;
            }else if(snapshot.Mode!="chat"){
                ids=(await Task.Run(()=>Endpoint.Get(a.Store,snapshot,true))).Models;
            }
            if(a==dsh&&snapshot.Mode=="chat"){source="DSH 模板候选";ids=new[]{snapshot.Model,"deepseek-flash"}.Distinct().ToArray();}
            if(editing!=p)return;
            if(ids.Length==0)throw new Notice("未返回模型，请手动输入模型 ID。");
            variants=found;
            var menu=new ContextMenu();
            foreach(string id in ids){
                var item=new MenuItem{Header=id,IsChecked=id==model.Text};
                item.Click+=delegate{model.Text=id;Say("已选择 "+id+"，保存后生效。");};
                menu.Items.Add(item);
            }
            Popup(target,menu);Say(source+" · "+ids.Length+" 个模型，保存后生效。");
        }catch(Exception ex){if(editing==p)Say(ex is Notice?ex.Message:"未能获取模型，请手动填写。",true);}
        finally{target.IsEnabled=true;target.Content="获取模型";}
    }
    async void Connectivity(){
        var a=Client;var p=editing;
        try{
            RequireSaved();var snapshot=Active.Copy();Say("正在检查…");
            string result=await Task.Run(delegate{
                if(snapshot.Mode!="chat")return Endpoint.Get(a.Store,snapshot,false).Summary;
                int code;var timer=System.Diagnostics.Stopwatch.StartNew();
                string output=DshAdapter.Probe(a.Info.Cli,Path.Combine(a.Store.Root,"probe"),"--profile web --dump-config",out code);
                if(code!=0||!output.Contains("agent-default-model"))throw new Notice("DSH 配置探测失败。");
                return "本机 DSH 配置可用 · "+timer.ElapsedMilliseconds+" ms · 未检查登录";
            });
            if(editing==p)Say(result);
        }catch(Exception ex){if(editing==p)Say(ex is Notice?ex.Message:"连接测试失败。",true);}
    }
    Profile ReadFields(){
        Profile p=editing.Copy();p.Name=name.Text.Trim();p.Url=url.Text.Trim();p.Model=model.Text.Trim();
        if(window.Text.Trim()=="")p.Window=0;
        else if(!long.TryParse(window.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out p.Window)||p.Window<1)
            throw new Notice("上下文窗口请填写正整数，或留空。");
        if(p.Mode=="relay"){
            if(native.IsChecked!=true)throw new Notice("请先确认接口协议。");
            p.Note=note.Text.Trim();if(Client==dsh)p.Provider=provider.Text.Trim();
        }
        p.Check();return p;
    }
    void Save(){
        var p=ReadFields();
        if(p.Mode=="relay"&&key.Password.Length>0&&MessageBox.Show(this,
            "请核对目标地址 "+p.Url+"\n仅允许该站专用密钥，请勿输入官方密钥或账号令牌。确认保存？",
            "确认中转站",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        Client.Save(p,key.Password);
        adding=false;Draw();Say("已保存并备份上一版，新实例使用最新配置。");
    }
    void NewRelay(Profile p){
        draft=p.Copy();draft.Id=Guid.NewGuid().ToString("N");draft.Secret="";
        if(store.Data.Items.Any(x=>x.Name==p.Name))draft.Name=p.Name.Substring(0,Math.Min(28,p.Name.Length))+" 副本";
        adding=true;Draw();dirty=true;
    }
    void Export(){
        if(dirty)throw new Notice("请先保存配置。");
        var dialog=new SaveFileDialog{Filter="脱敏配置|*.json",FileName=Product+"-profile.json"};
        if(dialog.ShowDialog(this)==true)Store.Atomic(dialog.FileName,Store.Utf.GetBytes(Transfer.Export(Active)));
    }
    void Import(){
        if(!Leave())return;
        var dialog=new OpenFileDialog{Filter="脱敏配置|*.json"};
        if(dialog.ShowDialog(this)!=true)return;
        if(new FileInfo(dialog.FileName).Length>16384)throw new Notice("配置过大。");
        var p=Transfer.Import(File.ReadAllText(dialog.FileName),selected);
        if(p.Mode=="relay"){NewRelay(p);return;}
        var target=store.Data.Items.Single(x=>x.Mode==p.Mode);
        store.Select(target.Id);adding=false;Draw();
        model.Text=p.Model;window.Text=p.Window==0?"":p.Window.ToString();editing.Effort=p.Effort;UpdateEffort();
        dirty=true;Say("内置项已载入模型参数，保留本机权限与密钥。请核对后保存。");
    }
}
}