using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CodexSwitch {
internal static class ChatProtocol {
    internal static string Arguments(Profile p,AntigravityAdapter agy){
        if(p.Agent==ClientKind.agy)return AntigravityAdapter.Arguments(p)+agy.Access+" --print --input-format stream-json --output-format stream-json";
        return (p.Mode=="chat"?"-c cli_auth_credentials_store=keyring ":"")+"exec --skip-git-repo-check --ephemeral "+(p.Workspace?"--sandbox workspace-write":"--dangerously-bypass-approvals-and-sandbox")+" -";
    }
    internal static string Input(string prompt,bool google){
        if(!google)return prompt;
        return new JavaScriptSerializer().Serialize(new {type="user",message=new {role="user",content=new[]{new {type="text",text=prompt}}}});
    }
    internal static string Answer(string output){
        var j=new JavaScriptSerializer();
        var chunks=new StringBuilder();
        foreach(string line in output.Split('\n')){
            if(!line.TrimStart().StartsWith("{"))continue;
            try{
                var row=j.Deserialize<Dictionary<string,object>>(line);
                object type,msg,content;
                if(!row.TryGetValue("type",out type))continue;
                if((string)type=="result"&&row.TryGetValue("result",out msg)&&msg is string&&!String.IsNullOrEmpty((string)msg))return (string)msg;
                if((string)type!="assistant"||!row.TryGetValue("message",out msg))continue;
                var message=msg as Dictionary<string,object>;
                if(message==null||!message.TryGetValue("content",out content))continue;
                if(content is string)chunks.AppendLine((string)content);
                else foreach(var item in ((IEnumerable)content).OfType<Dictionary<string,object>>()){
                    object text;if(item.TryGetValue("text",out text)&&Convert.ToString(item["type"])=="text")chunks.AppendLine(Convert.ToString(text));
                }
            }catch(ArgumentException){}catch(InvalidOperationException){}
        }
        return chunks.ToString().Trim();
    }
    internal static async Task<string> Run(Process child,string input,bool google){
        var stdout=child.StandardOutput.ReadToEndAsync();
        var drain=Task.Run(delegate{child.StandardError.BaseStream.CopyTo(Stream.Null);});
        using(var writer=new StreamWriter(child.StandardInput.BaseStream,new UTF8Encoding(false)))await writer.WriteLineAsync(Input(input,google));
        await Task.WhenAll(stdout,drain,Task.Run(()=>child.WaitForExit()));
        if(child.ExitCode!=0)throw new Notice("CLI 退出码 "+child.ExitCode+"。请检查模型、权限与认证，或切换至终端查看详情。");
        string text=google?Answer(stdout.Result):stdout.Result.Trim();
        if(text=="")throw new Notice("未解析到回复。请在终端核对结果，避免重复执行。");
        return text;
    }
}
internal partial class Shell {
    void Chat(ClientAdapter a){
        var p=a.Current.Copy();var dir=cwd;bool google=a==agy;
        if(!Publisher.Signed(a.Info.Cli,a.Kind))throw new Notice("请先检测签名有效的 CLI。");
        if(google&&!agy.Session)throw new Notice("当前 agy 不支持会话隔离。");
        if(p.Mode!="chat"&&!a.Store.HasKey(p))throw new Notice("请先保存专用密钥。");
        var win=new Window{Owner=this,Title=a.Title+"  /  "+p.Name+"   ·   AI Dev Switch",Width=780,Height=650,MinWidth=550,MinHeight=430,
            Background=B("Canvas"),FontFamily=FontFamily,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var dock=new DockPanel{Margin=new Thickness(20)};win.Content=dock;
        var top=Col(Txt(a.Title+"   /   "+p.Name+"   ·   "+(p.Model==""?"默认模型":p.Model),19,"Ink",true),
            Gap(Txt(dir,13,"Sub"),0,6),Gap(Txt(p.Workspace?"工作区写入  ·  需要交互审批时请用终端":"完全访问  ·  可直接执行命令和修改文件，请勿发送密钥",13,"Warn"),0,5,0,12));
        DockPanel.SetDock(top,Dock.Top);dock.Children.Add(top);
        Func<TextBox> editor=()=>new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=VerticalAlignment.Top,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(12,10,12,10),Height=Double.NaN,IsUndoEnabled=false};
        var history=editor();history.IsReadOnly=true;history.Background=B("Card");
        var input=editor();input.Height=95;input.MaxLength=32000;
        var statusLine=Txt("Ctrl + Enter 发送  ·  携带最近 24,000 字符对话",12,"Sub");
        var send=Btn("发送",delegate{},"main");
        var stop=Btn("停止",delegate{},"flat");stop.IsEnabled=false;
        var footer=Col(Gap(input,0,12),Gap(Pair(statusLine,Row(stop,send)),0,9));DockPanel.SetDock(footer,Dock.Bottom);
        dock.Children.Add(footer);dock.Children.Add(history);
        Process current=null;
        Action cancel=delegate{try{if(current!=null&&!current.HasExited)current.Kill();}catch{}};
        win.Closed+=delegate{cancel();};stop.Click+=delegate{cancel();};
        string previous="";
        send.Click+=async delegate{
            string message=input.Text.Trim();
            if(message==""||current!=null)return;
            send.IsEnabled=false;stop.IsEnabled=true;
            try{
                var saved=a.Store.Data.Items.SingleOrDefault(x=>x.Id==p.Id);
                if(saved==null||saved.Secret!=p.Secret||Transfer.Export(saved)!=Transfer.Export(p))throw new Notice("配置已变化，请重新打开对话窗口。");
                if(!Publisher.Signed(a.Info.Cli,a.Kind))throw new Notice("CLI 验签失败。");
                var env=google?agy.Prepare(p,dir,false):Launch.Prepare(a.Store,p,dir,false);
                var si=new ProcessStartInfo(a.Info.Cli,ChatProtocol.Arguments(p,agy)){
                    WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                    RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
                si.EnvironmentVariables.Clear();foreach(var item in env)si.EnvironmentVariables[item.Key]=item.Value;
                current=Process.Start(si);si.EnvironmentVariables.Clear();
                sessions.Track(current.Id,a.Title+" / "+p.Name+" 图形对话");
                statusLine.Text="正在运行   ·   PID "+current.Id;
                history.AppendText("我\n"+message+"\n\n");history.ScrollToEnd();input.Clear();
                string text=await ChatProtocol.Run(current,previous==""?message:"以下为历史对话，仅供上下文参考。\n"+previous+"\n当前请求\n"+message,google);
                if(p.Mode!="chat")text=text.Replace(env[google?"GEMINI_API_KEY":p.Variable],"[已隐藏]");
                history.AppendText(a.Title+"\n"+text+"\n\n");history.ScrollToEnd();
                previous+="\n用户\n"+message+"\n助手\n"+text;
                if(previous.Length>24000)previous=previous.Substring(previous.Length-24000);
                statusLine.Text="完成   ·   Ctrl + Enter 发送";
            }catch(Exception e){
                cancel();history.AppendText((e is Notice?e.Message:"任务已停止或启动失败，请用终端检查。")+"\n\n");
                history.ScrollToEnd();statusLine.Text="未完成";
            }finally{
                if(current!=null)current.Dispose();current=null;send.IsEnabled=true;stop.IsEnabled=false;
            }
        };
        input.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Control&&send.IsEnabled){send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));e.Handled=true;}};
        win.Show();input.Focus();
    }
}
}