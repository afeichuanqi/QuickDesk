using Microsoft.Win32;
using System.Windows.Controls.Primitives;
namespace QuickDesk;
partial class Shell
{
    static MenuItem Add(ItemsControl parent,string label,Action? run=null,string glyph="",bool enabled=true)
    {
        var m=new MenuItem{Header=label,IsEnabled=enabled};
        if(glyph!="")
        {
            var icon=new TextBlock{Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=15,HorizontalAlignment=HorizontalAlignment.Center};
            if(glyph=="\uE711")icon.Foreground=Brushes.IndianRed;
            else icon.SetResourceReference(TextBlock.ForegroundProperty,"Blue");
            m.Icon=icon;
        }
        if(run!=null)m.Click+=(_,e)=>{e.Handled=true;run();};
        parent.Items.Add(m);
        return m;
    }
    static void Sep(ItemsControl m)=>m.Items.Add(new Separator());
    void OpenMenu(ContextMenu m,UIElement? anchor=null)
    {
        hover?.Cancel();menus++;Hold();
        m.PlacementTarget=anchor??this;
        m.Placement=anchor!=null?PlacementMode.Bottom:PlacementMode.MousePoint;
        m.Closed+=(_,_)=>{menus--;Hold();};
        m.IsOpen=true;
    }
    internal ContextMenu MainMenu()
    {
        var m=new ContextMenu{MinWidth=180};
        Add(m,"隐藏/显示标题栏",()=>{S.TitleBar=!S.TitleBar;Changed();},"\uE890");
        Add(m,"隐藏/显示分组",()=>{S.GroupsBar=!S.GroupsBar;Changed();},"\uE890");
        Add(m,"隐藏/显示标签",()=>{S.TagsBar=!S.TagsBar;Changed();},"\uE890");
        Sep(m);
        Add(m,"转换到绝对路径",()=>ConvertAll(false),"\uE8AB");
        Add(m,"转换到相对路径",()=>ConvertAll(true),"\uE8AB");
        Sep(m);
        Add(m,"快捷键管理",ManageKeys,"\uE765");
        Add(m,"设置",Settings,"\uE713");
        Sep(m);
        Add(m,"重建所有图标",()=>RefreshIcons(null),"\uE72C");
        Add(m,"清理存储碎片",Compact,"\uE74D");
        Sep(m);Styles(m,null);Sep(m);
        var update=Add(m,"更新",UpdateApp,"\uE895");
        var dot=new System.Windows.Shapes.Ellipse{Width=7,Height=7,Fill=updateDot.Fill,
            HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top};
        dot.SetBinding(VisibilityProperty,new System.Windows.Data.Binding("Visibility"){Source=updateDot});
        var icon=(TextBlock)update.Icon;
        update.Icon=null;
        update.Icon=new Grid{Height=20,Children={icon,dot},VerticalAlignment=VerticalAlignment.Center};
        icon.VerticalAlignment=VerticalAlignment.Center;
        Add(m,"帮助说明",OpenReleases,"\uE897");
        Add(m,"关闭",Quit,"\uE711");
        return m;
    }
    void Styles(ContextMenu m,Tag? t)
    {
        var sizes=Add(m,t==null?"统一图标大小":"图标大小");
        var mode=Add(m,t==null?"统一查看方式":"查看方式");
        void Set(int? size,bool? list)
        {
            if(t==null&&!Ask($"将覆盖所有 {D.Pages.Count()} 个标签的这一项设置，并作为新标签默认值，继续吗？"))return;
            D.Style(t,size,list);Changed();
        }
        foreach(int n in Desk.Sizes)Add(sizes,n+" × "+n,()=>Set(n,null),(t?.Size??S.Size)==n?"\uE73E":"");
        foreach(bool list in new[]{false,true})Add(mode,list?"紧凑列表":"大图标网格",()=>Set(null,list),(t?.List??S.List)==list?"\uE73E":"");
    }
    void RecoverLayout()
    {
        S.TitleBar=S.GroupsBar=S.TagsBar=S.Lens=S.Menu=true;
        S.Width=419;S.Height=570;S.TagWidth=S.GroupWidth=72;S.NoTray=false;
        S.X=S.Y=null;EndSearch();ApplyAppearance();Reveal(false);
        var a=System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var r=ScreenHost.Rect(hwnd);
        ScreenHost.Fit(hwnd,a.Left+(a.Width-r.Width)/2,a.Top+(a.Height-r.Height)/2);Save();
    }
    void MainFromMenu(){if(!IsShowing)Reveal(false);Dispatcher.InvokeAsync(()=>OpenMenu(MainMenu()));}
    ContextMenu BackgroundMenu()
    {
        var m=new ContextMenu();
        if(vm.Page!=null){AddCommands(m,vm.Page);Sep(m);}
        Add(m,"新建分组",NewGroup,"\uE710");
        if(vm.Group!=null)Add(m,"新建标签",()=>NewTag(vm.Group),"\uE710");
        Sep(m);
        Add(m,"主菜单",MainFromMenu,"\uE700");
        Add(m,"恢复布局",RecoverLayout,"\uE777");
        Add(m,"备份数据",Backup,"\uE74E");
        Add(m,"恢复备份",Restore,"\uE8E5");
        return m;
    }
    ContextMenu TrayMenu()
    {
        var m=new ContextMenu();
        Add(m,"显示/隐藏",Toggle,"\uE7C4");
        Add(m,"搜索",Search,"\uE721");
        Add(m,"设置",()=>{if(!IsShowing)Reveal(false);Settings();},"\uE713");
        Add(m,"主菜单",MainFromMenu,"\uE700");
        Add(m,"恢复布局",RecoverLayout,"\uE777");
        Sep(m);Add(m,"退出",Quit,"\uE711");
        return m;
    }
    internal ContextMenu GroupMenu(Group? g)
    {
        var m=new ContextMenu{MinWidth=130};
        Add(m,"新建分组",NewGroup,"\uE710");
        if(g==null)return m;
        Add(m,"新建标签",()=>NewTag(g),"\uE710");
        Add(m,"重命名",()=>Rename(g),"\uE70F");
        Add(m,"删除分组",()=>Remove($"分组「{g.Name}」、{g.Tags.Count} 个标签和 {g.Tags.Sum(t=>t.Items.Count)} 个条目",()=>D.Groups.Remove(g)),"\uE711");
        Sep(m);
        int i=D.Groups.IndexOf(g);
        Add(m,"左移",()=>Reorder(D.Groups,g,i-1),"\uE76B",i>0);
        Add(m,"右移",()=>Reorder(D.Groups,g,i+1),"\uE76C",i<D.Groups.Count-1);
        return m;
    }
    internal ContextMenu TagMenu(Tag t)
    {
        var g=D.Groups.First(x=>x.Tags.Contains(t));
        int i=g.Tags.IndexOf(t);
        var m=new ContextMenu{MinWidth=140};
        Add(m,"新建标签",()=>NewTag(g),"\uE710");
        Add(m,"重命名",()=>Rename(t),"\uE70F");
        Add(m,"删除标签",()=>Remove($"标签「{t.Name}」和 {t.Items.Count} 个条目",()=>g.Tags.Remove(t)),"\uE711");
        Sep(m);
        var move=Add(m,"移动到",null,"\uE72A",D.Groups.Count>1);
        foreach(var other in D.Groups.Where(x=>x!=g))Add(move,other.Name,()=>MoveTag(t,other));
        Add(m,"上移",()=>Reorder(g.Tags,t,i-1),"\uE70E",i>0);
        Add(m,"下移",()=>Reorder(g.Tags,t,i+1),"\uE70D",i<g.Tags.Count-1);
        Sep(m);AddCommands(m,t);Sep(m);Styles(m,t);Sep(m);
        Add(m,"刷新本页图标",()=>RefreshIcons(t),"\uE72C");
        Add(m,"清空本页应用",()=>Remove($"「{t.Name}」的全部 {t.Items.Count} 个条目",t.Items.Clear),"\uE711",t.Items.Count>0);
        return m;
    }
    ContextMenu AddCommands(ContextMenu m,Tag page)
    {
        Add(m,"添加文件",()=>{
            var picker=new OpenFileDialog{Multiselect=true,DereferenceLinks=false};
            if(Dialog(()=>picker.ShowDialog(this))==true)Import(page,picker.FileNames);
        },"\uE8A5");
        Add(m,"添加文件夹",()=>{
            var picker=new OpenFolderDialog{Multiselect=true};
            if(Dialog(()=>picker.ShowDialog(this))==true)Import(page,picker.FolderNames);
        },"\uE8B7");
        Add(m,"添加网址",()=>Edit(page,new(){Kind=Kind.Url,Target="https://"}),"\uE774");
        Add(m,"添加系统功能",()=>Edit(page,new(){Kind=Kind.System,Target="settings"}),"\uE782");
        return m;
    }
    ContextMenu LinkMenu(Link l)
    {
        var page=D.Pages.First(t=>t.Items.Contains(l));
        var m=new ContextMenu();
        Add(m,"打开",()=>Launch(l),"\uE8A7");
        Add(m,"以管理员身份运行",()=>Launch(l,true),"\uEA18",l.Kind==Kind.Local&&new[]{".exe",".lnk",".msi",".bat",".cmd"}.Contains(Path.GetExtension(l.Target).ToLowerInvariant()));
        Add(m,"打开所在位置",()=>Locate(l),"\uE8B7",l.Kind==Kind.Local);
        Add(m,"复制路径或网址",()=>{try{Clipboard.SetText(l.Actual());}catch(Exception e){Notice(e.Message);}},"\uE8C8",l.Kind!=Kind.System);
        Add(m,"编辑",()=>Edit(page,l),"\uE70F");
        var move=Add(m,"移动到",null,"\uE72A",D.Pages.Count()>1);
        foreach(var g in D.Groups)foreach(var dest in g.Tags.Where(t=>t!=page))Add(move,g.Name+" / "+dest.Name,()=>MoveLink(l,dest));
        Add(m,"删除",()=>Remove($"1 个条目「{l.Name}」",()=>page.Items.Remove(l)),"\uE711");
        return m;
    }
    async void Locate(Link l)
    {
        try
        {
            await Task.Run(()=>{
                string path=l.Actual();
                if(!Path.Exists(path))throw new IOException("找不到文件，请重新定位。");
                using var p=Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){Arguments="/select,\""+path+"\"",UseShellExecute=false});
            });
        }catch(Exception e){Notice(e.Message);}
    }
    void Remove(string scope,Action remove)
    {
        if(S.Confirm&&!Ask("从启动器删除"+scope+"？\n磁盘上的文件将保留。"))return;
        remove();
        try{keys.Apply(Bindings(D),true);}catch(Exception e){Notice(e.Message);}
        Changed();
    }
}
