namespace QuickDesk;
partial class Shell
{
    void Settings()
    {
        try{Dialog(BuildSettings(Startup.Enabled).ShowDialog);}
        catch(Exception e){Notice(e.Message);}
    }
    internal Window BuildSettings(bool startup)
    {
        var next=Store.Decode(Store.Encode(D));
        var o=next.Settings;
        var nav=new StackPanel{Width=70,Margin=new(1,3,1,0)};
        var rail=new Border{BorderThickness=new(0,0,1,0),Child=nav};
        rail.SetResourceReference(Border.BorderBrushProperty,"Line");
        var root=new DockPanel();
        root.Children.Add(rail);
        var pages=new[]{new StackPanel(),new StackPanel(),new StackPanel()};
        var host=new ScrollViewer{Margin=new(31,7,30,0),HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        root.Children.Add(host);
        var labels=new[]{"常规","操作","界面"};
        void Select(int index)
        {
            nav.Children.Clear();
            for(int i=0;i<3;i++)
            {
                int n=i;
                var b=Row(labels[i],i==index);
                b.Click+=(_,_)=>Select(n);nav.Children.Add(b);
            }
            host.Content=pages[index];host.ScrollToTop();
        }
        List<Action> saves=[];
        CheckBox Check(int page,string text,bool on,Action<bool> save,bool add=true)
        {
            var check=new CheckBox{Content=text,IsChecked=on,Height=26,VerticalContentAlignment=VerticalAlignment.Center};
            saves.Add(()=>save(check.IsChecked==true));
            if(add)pages[page].Children.Add(check);
            return check;
        }
        void Field(int page,string label,Control box,CheckBox? extra=null)
        {
            var line=new DockPanel{Height=34};
            line.Children.Add(Label(label,110));
            if(extra!=null){extra.Margin=new(10,0,0,0);DockPanel.SetDock(extra,Dock.Right);line.Children.Add(extra);}
            line.Children.Add(box);
            pages[page].Children.Add(line);
        }
        TextBox Number(int page,string label,int initial,Action<int> save,int min=0,int max=int.MaxValue)
        {
            var input=new TextBox{Text=initial.ToString()};
            saves.Add(()=>{
                if(!int.TryParse(input.Text,out var n)||n<min||n>max)
                {
                    Select(page);input.Focus();input.SelectAll();
                    input.BorderBrush=Brushes.IndianRed;
                    throw new ArgumentException(label+" 请输入 "+min+" 到 "+max+" 的整数。");
                }
                save(n);
            });
            return input;
        }
        bool boot=startup;
        Check(0,"开机启动",startup,v=>boot=v);
        Check(0,"启动时隐藏",o.Hidden,v=>o.Hidden=v);
        Check(0,"隐藏托盘图标",o.NoTray,v=>o.NoTray=v);
        Check(0,"屏幕边缘自动隐藏和唤出",o.Edge,v=>o.Edge=v);
        Check(0,"允许桌面四角隐藏",o.Corners,v=>o.Corners=v);
        Check(0,"窗口始终置顶",o.Pin,v=>o.Pin=v);
        Check(0,"全屏勿扰模式",o.Dnd,v=>o.Dnd=v);
        Check(0,"删除需要确认",o.Confirm,v=>o.Confirm=v);
        Check(0,"记录启动次数",o.Count,v=>o.Count=v);
        var key=KeyBox(o.ToggleKey);var search=KeyBox(o.SearchKey);
        Field(1,"显示/隐藏快捷键",key);
        Field(1,"搜索快捷键",search);
        Field(1,"搜索结果数限制",Number(1,"搜索结果数限制",o.Limit,v=>o.Limit=v));
        Check(1,"附加Everything搜索结果(16条)",o.Everything,v=>o.Everything=v);
        Check(1,"鼠标中键显/隐主界面",o.Middle,v=>o.Middle=v);
        Check(1,"双击桌面显/隐主界面",o.Desktop,v=>o.Desktop=v);
        Check(1,"双击任务栏显/隐主界面",o.Taskbar,v=>o.Taskbar=v);
        Check(1,"跟随鼠标位置显示",o.Follow,v=>o.Follow=v);
        Check(1,"失去焦点后隐藏",o.Blur,v=>o.Blur=v);
        Check(1,"启动快捷方式后隐藏",o.After,v=>o.After=v);
        Check(1,"双击启动快捷方式",o.Double,v=>o.Double=v);
        void Hover(string name,bool on,Action<bool> set,int delay,Action<int> duration)
        {
            var line=new DockPanel{Height=28};
            var check=Check(1,"鼠标滑动激活"+name,on,set,false);
            line.Children.Add(check);
            line.Children.Add(Label("   → 激活延迟(毫秒)  "));
            line.Children.Add(Number(1,name+"延迟",delay,duration));
            pages[1].Children.Add(line);
        }
        Hover("分组",o.HoverGroup,v=>o.HoverGroup=v,o.GroupDelay,v=>o.GroupDelay=v);
        Hover("标签",o.HoverTag,v=>o.HoverTag=v,o.TagDelay,v=>o.TagDelay=v);
        var theme=new ComboBox{SelectedValuePath="Tag"};
        theme.Items.Add(new ComboBoxItem{Content="跟随系统",Tag="system"});
        theme.Items.Add(new ComboBoxItem{Content="浅色",Tag="light"});
        theme.Items.Add(new ComboBoxItem{Content="深色",Tag="dark"});
        theme.SelectedValue=o.Theme;
        theme.SelectionChanged+=(_,_)=>{
            if(theme.SelectedValue is not string mode)return;
            previewTheme=mode;
            App.Theme(mode);
        };
        Field(2,"主题",theme);
        Field(2,"分组栏宽(默认76)",Number(2,"分组栏宽",o.GroupWidth,v=>o.GroupWidth=v,36,500),Check(2,"分组栏宽度自适应",o.AutoGroup,v=>o.AutoGroup=v,false));
        Field(2,"标签栏宽(默认72)",Number(2,"标签栏宽",o.TagWidth,v=>o.TagWidth=v,36,500),Check(2,"标签栏高度自适应",o.AutoTag,v=>o.AutoTag=v,false));
        var align=Line(Label("标签名对齐方式",110));align.Height=34;
        var boxes=new List<CheckBox>();
        foreach(var (text,value) in new[]{("左对齐",TextAlignment.Left),("居中",TextAlignment.Center),("右对齐",TextAlignment.Right)})
        {
            var choice=Check(2,text,o.Align==value,v=>{if(v)o.Align=value;},false);
            choice.Width=72;boxes.Add(choice);align.Children.Add(choice);
            choice.Click+=(_,_)=>{foreach(var c in boxes)c.IsChecked=c==choice;};
        }
        pages[2].Children.Add(align);
        Check(2,"显示标题栏日期",o.Date,v=>o.Date=v);
        Check(2,"显示标题栏搜索按钮",o.Lens,v=>o.Lens=v);
        Check(2,"显示标题栏菜单按钮",o.Menu,v=>o.Menu=v);
        Check(2,"链接名称单行显示",o.Single,v=>o.Single=v);
        Check(2,"显示链接提示",o.Tips,v=>o.Tips=v);
        Select(0);
        var dialog=Form("设置",528,448,root,()=>{
            foreach(var action in saves)action();
            o.Theme=(string)theme.SelectedValue;o.ToggleKey=key.Text;o.SearchKey=search.Text;
            foreach(var box in new[]{key,search})if(box.Text!="")
                try{HotKeys.Parse(box.Text);}catch{Select(1);box.Focus();throw;}
            ApplyConfig(next,boot==startup?null:boot);
        },true);
        dialog.Closed+=(_,_)=>{
            previewTheme=null;
            App.Theme(S.Theme);
        };
        return dialog;
    }
}
