using Microsoft.Win32;
namespace QuickDesk;
partial class Shell
{
    T Dialog<T>(Func<T> show)
    {
        modal++;hover?.Cancel();
        try{return show();}
        finally{modal--;Hold();}
    }
    Window ActiveOwner=>OwnedWindows.OfType<Window>().LastOrDefault(w=>w.IsVisible)??this;
    void Notice(string message)=>Dialog(()=>ActiveOwner.IsVisible?MessageBox.Show(ActiveOwner,message,Product.Name):MessageBox.Show(message,Product.Name));
    bool Ask(string message)=>Dialog(()=>MessageBox.Show(ActiveOwner,message,Product.Name,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No))==MessageBoxResult.Yes;
    static Button Btn(string text,Action run,int width=60,bool frame=true)
    {
        var b=new Button{Content=text,Height=28,Width=width,Padding=new(0),BorderThickness=new(frame?1:0),Margin=new(5,0,5,0)};
        b.Click+=(_,_)=>run();return b;
    }
    static TextBlock Label(string text,double width=double.NaN)=>new(){Text=text,Width=width,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    static StackPanel Line(params UIElement[] items)
    {
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        foreach(var item in items)row.Children.Add(item);
        return row;
    }
    static TextBox KeyBox(string initial)
    {
        var box=new TextBox{Text=initial,IsReadOnly=true,ToolTip="直接按组合键，按退格键或 Delete 清除"};
        box.PreviewKeyDown+=(_,e)=>{
            if(e.Key is Key.Escape or Key.Tab)return;
            e.Handled=true;
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(key is Key.Delete or Key.Back){box.Clear();return;}
            if(key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)return;
            var mods=Keyboard.Modifiers;
            box.Text=(mods.HasFlag(ModifierKeys.Control)?"Ctrl + ":"")+(mods.HasFlag(ModifierKeys.Alt)?"Alt + ":"")+
              (mods.HasFlag(ModifierKeys.Shift)?"Shift + ":"")+(mods.HasFlag(ModifierKeys.Windows)?"Win + ":"")+key;
        };
        return box;
    }
    Window Form(string title,int w,int h,FrameworkElement content,Action submit,bool settings=false)
    {
        var dialog=new Window{Style=(Style)FindResource("Frame"),Title=title,Width=w,Height=h,Owner=this,
            ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Topmost=Topmost};
        var layout=new DockPanel();
        var bar=new DockPanel{Background=B("Bar"),Height=31};
        var close=Btn("×",dialog.Close,25,false);close.FontSize=20;close.Foreground=B("Muted");
        DockPanel.SetDock(close,Dock.Right);bar.Children.Add(close);
        var caption=Label((settings?"⚙  ":"")+title);caption.Margin=new(8,0,0,0);bar.Children.Add(caption);
        bar.MouseLeftButtonDown+=(_,e)=>{if(!e.Handled)dialog.DragMove();};
        DockPanel.SetDock(bar,Dock.Top);layout.Children.Add(bar);
        var bottom=new DockPanel{Height=40,Margin=new(7,0,4,2)};
        var ok=Btn("确定",()=>{
            try{submit();dialog.DialogResult=true;}
            catch(Exception e){MessageBox.Show(dialog,e.Message,title,MessageBoxButton.OK,MessageBoxImage.Warning);}
        });
        ok.IsDefault=true;
        var cancel=Btn("取消",dialog.Close);cancel.IsCancel=true;
        var buttons=Line(ok,cancel);
        DockPanel.SetDock(buttons,Dock.Right);bottom.Children.Add(buttons);
        if(settings)
        {
            var links=Line(Btn("更新记录",()=>Help("更新记录.txt"),68,false),Btn("帮助",()=>Help(),40,false),Btn("打赏",()=>Online(false),40,false));
            foreach(Button b in links.Children){b.Foreground=B("Blue");b.Content=new TextBlock{Text=(string)b.Content,TextDecorations=TextDecorations.Underline};}
            DockPanel.SetDock(links,Dock.Right);bottom.Children.Add(links);
            var version=Label("v"+Product.Version.ToString(3));version.Foreground=B("Muted");bottom.Children.Add(version);
        }
        DockPanel.SetDock(bottom,Dock.Bottom);layout.Children.Add(bottom);layout.Children.Add(content);
        dialog.Content=new Border{BorderBrush=B("Line"),BorderThickness=new(1),Child=layout};
        return dialog;
    }
    static string Required(TextBox box,string label)
    {
        if(!string.IsNullOrWhiteSpace(box.Text))return box.Text.Trim();
        box.Focus();throw new ArgumentException("请填写"+label);
    }
    void NameDialog(string title,string old,Action<string> commit)
    {
        var input=new TextBox{Margin=new(14),Text=old};
        var dialog=Form(title,328,128,input,()=>{commit(Required(input,"名称"));Changed();});
        dialog.Loaded+=(_,_)=>{input.Focus();input.SelectAll();};
        Dialog(dialog.ShowDialog);
    }
    void NewGroup()=>NameDialog("新建分组","",s=>D.NewGroup(s));
    void NewTag(Group g)=>NameDialog("新建标签","",s=>{D.Active=g.Id;D.NewTag(g,s);});
    void Rename(Entity e)=>NameDialog("重命名",e.Name,s=>e.Name=s);
    void ApplyConfig(Desk next,bool? startup)
    {
        next.Check();
        var old=D;
        bool change=startup.HasValue&&Startup.Enabled!=startup;
        try
        {
            mouse.Apply(next.Settings);
            keys.Apply(Bindings(next));
            if(change)Startup.Enabled=startup!.Value;
            writes.GetAwaiter().GetResult();
            store.Save(next);
        }
        catch
        {
            mouse.Apply(old.Settings);
            try{keys.Apply(Bindings(old),true);}catch(InvalidOperationException){}
            if(change&&Startup.Enabled==startup)Startup.Enabled=!startup!.Value;
            throw;
        }
        vm.Change(next);ApplyAppearance();
    }
    void Edit(Tag page,Link link)
    {
        var panel=new StackPanel{Margin=new(16,10,12,0)};
        var name=new TextBox{Text=link.Name};
        var target=new TextBox{Text=link.Target};
        var work=new TextBox{Text=link.Work};
        var args=new TextBox{Text=link.Args};
        var icon=new TextBox{Text=link.Icon};
        var remark=new TextBox{Text=link.Remark,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=57};
        var hot=KeyBox(link.Key);
        var actions=Product.Actions.ToArray();
        var sys=new ComboBox{ItemsSource=actions.Select(x=>x.Value.Name),SelectedIndex=Array.FindIndex(actions,x=>x.Key==link.Target)};
        sys.SelectionChanged+=(_,_)=>{if(sys.SelectedIndex>=0)name.Text=actions[sys.SelectedIndex].Value.Name;};
        if(link.Kind==Kind.System&&name.Text=="")name.Text=Product.Actions[link.Target].Name;
        void Field(string text,Control value,bool browse=false,int height=34)
        {
            var row=new DockPanel{Height=height};
            row.Children.Add(Label(text,76));
            if(browse)
            {
                var pick=Btn("…",()=>{
                    if(value==work)
                    {
                        var dir=new OpenFolderDialog();
                        if(dir.ShowDialog(ActiveOwner)==true)work.Text=dir.FolderName;
                    }
                    else
                    {
                        var file=new OpenFileDialog{DereferenceLinks=false};
                        if(file.ShowDialog(ActiveOwner)==true)((TextBox)value).Text=file.FileName;
                    }
                },32);
                DockPanel.SetDock(pick,Dock.Right);row.Children.Add(pick);
            }
            row.Children.Add(value);panel.Children.Add(row);
        }
        bool local=link.Kind==Kind.Local;
        Field("名称",name);
        var targetLabel=link.Kind switch { Kind.System=>"系统功能", Kind.Url=>"网址", _=>"目标" };
        Field(targetLabel,link.Kind==Kind.System?sys:target,local);
        if(local)
        {
            Field("启动参数",args);Field("起始目录",work,true);
            void Sync(){args.IsEnabled=work.IsEnabled=!target.Text.Trim('"').EndsWith(".lnk",StringComparison.OrdinalIgnoreCase);}
            target.TextChanged+=(_,_)=>Sync();Sync();
        }
        Field("自定义图标",icon,true);Field("快捷键",hot);
        Field("备注",remark,height:62);
        panel.Children.Add(Label(local?"快捷方式 (.lnk) 沿用自身参数及起始目录。":"按退格键可清除快捷键。"));
        var dialog=Form(page.Items.Contains(link)?"编辑快捷方式":"添加快捷方式",456,local?386:318,panel,()=>{
            var l=link.Copy();
            l.Target=link.Kind==Kind.System?actions[sys.SelectedIndex].Key:Required(target,"目标");
            if(l.Kind==Kind.Url)
            {
                if(!Product.Web(l.Target)){target.Focus();throw new ArgumentException("请输入有效的 HTTP 或 HTTPS 网址。");}
                if(name.Text.Trim()=="")name.Text=new Uri(l.Target).Host;
            }
            l.Name=Required(name,"名称");l.Args=args.Text;l.Work=work.Text.Trim();l.Icon=icon.Text.Trim();l.Key=hot.Text;l.Remark=remark.Text;
            var next=Store.Decode(Store.Encode(D));
            var list=next.Pages.First(t=>t.Id==page.Id).Items;
            int i=list.FindIndex(x=>x.Id==l.Id);
            if(i<0)list.Add(l);else list[i]=l;
            ApplyConfig(next,null);
        });
        Dialog(dialog.ShowDialog);
    }
    void ManageKeys()
    {
        var next=Store.Decode(Store.Encode(D));
        var rows=new StackPanel{Margin=new(10)};
        var apply=new List<Action>();
        Window? dialog=null;
        void Bind(string text,string value,Action<string> set,Hit? hit=null)
        {
            var box=KeyBox(value);box.Width=176;
            apply.Add(()=>set(box.Text));
            var label=Label(text,202);label.ToolTip=text;
            var row=Line(label,box);
            row.Height=34;
            row.Children.Add(Btn("清除",()=>box.Clear(),42));
            if(hit!=null)row.Children.Add(Btn("定位",()=>{
                dialog!.Close();EndSearch();
                var g=D.Groups.First(g=>g.Id==hit.Group!.Id);
                vm.Navigate(g,g.Tags.First(t=>t.Id==hit.Tag!.Id));Save();
                int index=vm.Page!.Items.FindIndex(l=>l.Id==hit.Item.Id);
                while(tiles.Children.Count<=index)
                {
                    int before=tiles.Children.Count;
                    scroll.ScrollToVerticalOffset(scroll.ScrollableHeight);scroll.UpdateLayout();MoreTiles();
                    if(tiles.Children.Count==before)break;
                }
                if(index>=0&&index<tiles.Children.Count){var b=(Button)tiles.Children[index];b.Focus();b.BringIntoView();}
            },42));
            rows.Children.Add(row);
        }
        Bind("显示/隐藏主界面",S.ToggleKey,v=>next.Settings.ToggleKey=v);
        Bind("搜索",S.SearchKey,v=>next.Settings.SearchKey=v);
        foreach(var h in next.All().Where(h=>h.Item.Key!=""))Bind(h.Item.Name+" · "+h.Location,h.Item.Key,v=>h.Item.Key=v,h);
        rows.Children.Add(Label("在快捷方式的右键菜单中选择“编辑”可新增绑定。"));
        dialog=Form("快捷键管理",536,384,new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},()=>{
            foreach(var a in apply)a();ApplyConfig(next,null);
        });
        Dialog(dialog.ShowDialog);
    }
}
