using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Input;

namespace CodexSwitch {
internal static class FolderPicker {
    [ComImport,Guid("42f85136-db7e-439c-85f1-e4075d135fc8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Dialog {
        [PreserveSig]int Show(IntPtr parent);
        void SetFileTypes();void SetFileTypeIndex();void GetFileTypeIndex();void Advise();void Unadvise();
        void SetOptions(uint options);void GetOptions(out uint options);void SetDefaultFolder();
        void SetFolder(Item item);void GetFolder();void GetCurrentSelection();void SetFileName();void GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)]string title);void SetOkButtonLabel();void SetFileNameLabel();
        void GetResult(out Item item);
    }
    [ComImport,Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Item {
        void BindToHandler();void GetParent();
        void GetDisplayName(uint type,[MarshalAs(UnmanagedType.LPWStr)]out string result);
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
    static extern void SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,out Item item);
    internal static string Pick(Window owner,string cwd){
        var d=(Dialog)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")));
        Item start=null,result=null;
        try{
            uint flags;d.GetOptions(out flags);d.SetOptions(flags|0x20|0x40|0x800|0x02000000);
            d.SetTitle("选择项目目录");
            if(Directory.Exists(cwd)){
                Guid id=typeof(Item).GUID;
                SHCreateItemFromParsingName(cwd,IntPtr.Zero,ref id,out start);d.SetFolder(start);
            }
            if(d.Show(new WindowInteropHelper(owner).Handle)!=0)return null;
            d.GetResult(out result);
            string path;result.GetDisplayName(0x80058000,out path);return path;
        }finally{
            if(start!=null)Marshal.ReleaseComObject(start);
            if(result!=null)Marshal.ReleaseComObject(result);
            Marshal.ReleaseComObject(d);
        }
    }
}
internal partial class Shell {
    void Persist(){options.Save(codex.Store.Root);}
    void SetDirectory(string value){
        if(value==null)return;
        string path=Path.GetFullPath(value.Trim().Trim('"'));
        if(!Directory.Exists(path))throw new Notice("请选择已存在的项目文件夹。");
        if(!Leave())return;
        var bytes=ProtectedData.Protect(Store.Utf.GetBytes(path),null,DataProtectionScope.CurrentUser);
        if(File.Exists(projectFile)){
            Store.Guard(projectFile);
            Store.Atomic(projectFile+"."+DateTime.UtcNow.Ticks+".bak",File.ReadAllBytes(projectFile));
            Store.Trim(Path.GetDirectoryName(projectFile),"project.dat.*.bak",5);
        }
        Store.Atomic(projectFile,bytes);cwd=path;options.Visit(path);Persist();Draw();
        bool writable=lastWritable;Say(writable?"项目目录已切换，已验证可写。":"当前 Windows 用户无法写入此目录，请检查目录权限。",!writable);
    }
    bool lastWritable {get{return Directory.Exists(cwd)&&Platform.CanWrite(cwd);}}
    void CheckProject(){
        if(!lastWritable)throw new Notice("项目不存在或 Windows 拒绝写入。请选择可写目录，或从普通桌面启动本工具。");
    }
    static void Popup(Button button,ContextMenu menu){
        menu.PlacementTarget=button;menu.Placement=PlacementMode.Bottom;menu.MaxHeight=340;menu.IsOpen=true;
    }
    FrameworkElement Workspace(){
        var path=new TextBox{Text=cwd,ToolTip=cwd};
        path.KeyDown+=(o,e)=>{if(e.Key==Key.Enter){Try(()=>SetDirectory(path.Text));e.Handled=true;}};
        var recent=Btn("最近 ▾",delegate{});
        recent.Click+=delegate{
            var menu=new ContextMenu();
            foreach(string item in options.Pinned.Concat(options.Recent).Distinct(StringComparer.OrdinalIgnoreCase)){
                var entry=new MenuItem{Header=(options.Pinned.Contains(item)?"★  ":"")+item,ToolTip=item,MaxWidth=620};
                entry.Click+=delegate{Try(()=>SetDirectory(item));};menu.Items.Add(entry);
            }
            if(menu.Items.Count>0)Popup(recent,menu);else Say("暂无最近项目，选择目录后将自动记录。");
        };
        bool pinned=options.Pinned.Contains(cwd);
        var star=Btn(pinned?"★ 取消置顶":"☆ 置顶",delegate{
            if(!Leave())return;
            if(pinned)options.Pinned.Remove(cwd);else options.Pinned.Add(cwd);
            Persist();Draw();
        },"flat");
        var actions=Row(star,Btn("资源管理器",delegate{Process.Start(Path.Combine(Environment.SystemDirectory,"explorer.exe"),"\""+cwd+"\"");},"flat"));
        var choose=Btn("选择目录",()=>SetDirectory(FolderPicker.Pick(this,cwd)));
        return Box(Col(Pair(Txt("项目目录",16,"Ink",true),actions),
            Gap(Pair(path,Row(Gap(recent,8,0,8),choose)),0,5)),"Card",14);
    }
}
}