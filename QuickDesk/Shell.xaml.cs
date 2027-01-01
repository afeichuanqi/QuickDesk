using System.Windows.Interop;
using System.Windows.Threading;
using System.Globalization;
using System.ComponentModel;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
namespace QuickDesk;

partial class Shell : Window
{
    readonly Store store;
    readonly DeskViewModel vm;
    Desk D=>vm.Data;
    Options S=>D.Settings;
    readonly MouseTriggers mouse;
    HotKeys keys=null!;
    Forms.NotifyIcon? tray;
    IntPtr hwnd;
    bool quitting,dragging,loading,launching,searching;
    bool inSizeMove,positionUpdatePending;
    bool pointerVisitedDock;
    Drawing.Point? cursorAtHide;
    string? previewTheme;
    DockSide armedEdges;
    int modal,menus;
    long hold;
    static readonly TimeSpan idleInterval=TimeSpan.FromMilliseconds(125);
    static readonly TimeSpan dockWakeInterval=TimeSpan.FromMilliseconds(32);
    static readonly TimeSpan dockExitInterval=TimeSpan.FromMilliseconds(16);
    readonly DispatcherTimer pulse=new(){Interval=idleInterval};
    readonly DispatcherTimer debounce=new(){Interval=TimeSpan.FromMilliseconds(280)};
    Task writes=Task.CompletedTask;
    string? writeError;
    internal Shell(Store store,Desk data)
    {
        this.store=store;
        vm=new(data);
        DataContext=vm;
        InitializeComponent();
        brand.Text=Title=Product.Name;
        Width=S.Width;Height=S.Height;
        mouse=new(()=>{if(!Busy&&(!S.Dnd||!ScreenHost.Full(hwnd,Forms.Screen.FromPoint(Forms.Cursor.Position))))Toggle();});
        vm.PropertyChanged+=(_,e)=>{
            if(e.PropertyName==nameof(DeskViewModel.Page))ShowPage();
            else if(e.PropertyName==null)Draw();
        };
        debounce.Tick+=(_,_)=>Save();
        pulse.Tick+=(_,_)=>Tick();
        MouseEnter+=(_,_)=>pointerVisitedDock=true;
        MouseLeave+=(_,_)=>{if(IsShowing)UpdateDockVisibility();};
        top.MouseLeftButtonDown+=MoveWindow;
        panel.MouseLeftButtonDown+=MoveWindow;
        hide.Click+=(_,_)=>Conceal();
        lens.Click+=(_,_)=>Search();
        menu.Click+=(_,_)=>OpenMenu(MainMenu(),menu);
        back.Click+=(_,_)=>EndSearch();
        query.TextChanged+=(_,_)=>RunSearch();
        query.PreviewKeyDown+=SearchKey;
        results.PreviewKeyDown+=SearchKey;
        Hit? pressed=null;
        results.PreviewMouseLeftButtonDown+=(_,e)=>{
            pressed=e.ClickCount==(S.Double?2:1)&&e.OriginalSource is DependencyObject o&&ItemsControl.ContainerFromElement(results,o) is ListBoxItem {DataContext:Hit h}?h:null;
        };
        results.PreviewMouseLeftButtonUp+=(_,e)=>{
            if(pressed!=null&&e.OriginalSource is DependencyObject o&&ItemsControl.ContainerFromElement(results,o) is ListBoxItem {DataContext:Hit h}&&ReferenceEquals(h,pressed))Launch(h.Item);
            pressed=null;
        };
        empty.Click+=(_,_)=>{if(vm.Group==null)NewGroup();else if(vm.Page==null)NewTag(vm.Group);else OpenMenu(AddCommands(new ContextMenu(),vm.Page),empty);};
        groupScroll.PreviewMouseWheel+=(_,e)=>{groupScroll.ScrollToHorizontalOffset(groupScroll.HorizontalOffset-Math.Sign(e.Delta)*S.GroupWidth);e.Handled=true;};
        groupBar.MouseRightButtonUp+=(_,e)=>{OpenMenu(GroupMenu(null));e.Handled=true;};
        tagBar.MouseRightButtonUp+=(_,e)=>{if(vm.Group!=null){var m=new ContextMenu();Add(m,"新建标签",()=>NewTag(vm.Group),"\uE710");OpenMenu(m);e.Handled=true;}};
        MouseRightButtonUp+=(_,_)=>OpenMenu(BackgroundMenu());
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){if(searchRow.IsVisible)EndSearch();else Conceal();e.Handled=true;}
            if(e.Key==Key.Home&&Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)){RecoverLayout();e.Handled=true;}
            if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){Search();e.Handled=true;}
            if(e.Key==Key.Apps){OpenMenu(Keyboard.FocusedElement is Button b?b.Tag switch{Group g=>GroupMenu(g),Tag t=>TagMenu(t),Link l=>LinkMenu(l),_=>BackgroundMenu()}:BackgroundMenu());e.Handled=true;}
        };
        DragEnter+=DragOverDesk;
        DragOver+=DragOverDesk;
        Drop+=DropOnDesk;
        DragLeave+=(_,_)=>Hold();
        scroll.ScrollChanged+=(_,_)=>MoreTiles();
        body.SizeChanged+=(_,_)=>{if(vm.Page?.List==true)RenderPage(false);else MoreTiles();};
        LocationChanged+=(_,_)=>PositionChanged();
        SizeChanged+=(_,_)=>PositionChanged();
        StateChanged+=(_,_)=>{
            if(WindowState==WindowState.Maximized)Dispatcher.InvokeAsync(()=>{
                if(!quitting&&WindowState==WindowState.Maximized)WindowState=WindowState.Normal;
            });
        };
        Deactivated+=async (_,_)=>{await Task.Delay(250);if(IsShowing&&S.Blur&&!Busy&&!IsActive&&Ready)Conceal();};
        Closing+=(_,e)=>{if(!quitting){e.Cancel=true;Conceal();}};
    }
    public void Start()
    {
        hwnd=new WindowInteropHelper(this).EnsureHandle();
        ScreenHost.DisableMaximize(hwnd);
        HwndSource.FromHwnd(hwnd)!.AddHook(WndProc);
        keys=new(hwnd);
        tray=new Forms.NotifyIcon{Text=Product.Name,Icon=Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??Drawing.SystemIcons.Application};
        tray.MouseClick+=(_,e)=>Dispatcher.InvokeAsync(()=>{
            if(e.Button==Forms.MouseButtons.Left)Toggle();
            else if(e.Button==Forms.MouseButtons.Right)OpenMenu(TrayMenu());
        });
        ApplyAppearance();
        try{keys.Apply(Bindings(D),true);}catch(Exception ex){Notice(ex.Message+"\n可通过主菜单的快捷键管理修改。");}
        try{mouse.Apply(S);}catch(Exception ex){S.Middle=S.Desktop=S.Taskbar=false;Notice(ex.Message);}
        pulse.Start();
        if(!S.Hidden)Reveal(false);
        else if(S.Edge&&S.X is int x&&S.Y is int y)
        {
            ScreenHost.Fit(hwnd,x,y);
            ArmEdgeReveal();
        }
    }
    IntPtr WndProc(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)
    {
        const int systemCommand=0x0112, maximize=0xf030, commandMask=0xfff0;
        const int moving=0x0216, enterSizeMove=0x0231, exitSizeMove=0x0232;
        if(msg==systemCommand&&(w.ToInt64()&commandMask)==maximize)
        {
            handled=true;
            return 0;
        }
        if(msg==enterSizeMove)inSizeMove=true;
        if(msg==exitSizeMove){inSizeMove=false;PositionChanged();}
        if(msg==moving&&l!=IntPtr.Zero&&ScreenHost.KeepDragVisible(l))
        {
            handled=true;
            return new IntPtr(1);
        }
        if(msg==0x312){handled=true;Dispatcher.InvokeAsync(()=>{if(modal==0&&!quitting)keys.Invoke((int)w);});}
        const int settingChange=0x1a,themeChanged=0x031a;
        if(msg is settingChange or themeChanged)
            Dispatcher.InvokeAsync(()=>{
                if((previewTheme??S.Theme)=="system")App.Theme("system");
            });
        bool workAreaChanged=msg==0x7e||msg==settingChange&&w==(IntPtr)0x2f;
        const int powerBroadcast=0x0218, resumeAutomatic=0x12, dpiChanged=0x02e0;
        if(workAreaChanged||msg==dpiChanged||(msg==powerBroadcast&&w==(IntPtr)resumeAutomatic))
            Dispatcher.InvokeAsync(()=>{
                if(IsShowing)PositionChanged();
                else UpdateDockVisibility();
            },DispatcherPriority.Background);
        if(msg==0x11)Save();
        return 0;
    }
    IEnumerable<(string,Action)> Bindings(Desk d)
    {
        yield return(d.Settings.ToggleKey,Toggle);
        yield return(d.Settings.SearchKey,Search);
        foreach(var l in d.Links)if(l.Key!="")yield return(l.Key,()=>Launch(l));
    }
    void ApplyAppearance()
    {
        App.Theme(S.Theme);
        Topmost=S.Pin;
        if(tray!=null)tray.Visible=!S.NoTray;
        MinWidth=Math.Max(250,S.TagsBar?S.TagWidth+140:250);
        Width=Math.Max(MinWidth,S.Width);
        Height=S.Height;
        Draw();
    }
    void MoveWindow(object sender,MouseButtonEventArgs e)
    {
        if(e.Handled||e.LeftButton!=MouseButtonState.Pressed||searching)return;
        StopDockSlide();
        e.Handled=true;dragging=true;
        try
        {
            DragMove();
            if(WindowState==WindowState.Normal&&!ScreenHost.IsZoomed(hwnd))
            {
                ScreenHost.Fit(hwnd);
                if(S.Edge)ScreenHost.SnapToEdge(hwnd,S.Corners,EdgePixels(16));
            }
        }
        finally{dragging=false;Hold();PositionChanged();}
    }
    bool InteractionBusy=>modal>0||menus>0||dragging||inSizeMove||launching||loading;
    bool Busy=>InteractionBusy||Mouse.LeftButton==MouseButtonState.Pressed;
    bool Ready=>Environment.TickCount64>hold;
    void Hold()=>hold=Environment.TickCount64+750;
    bool CanUpdatePosition=>hwnd!=0&&IsVisible&&IsLoaded&&WindowState==WindowState.Normal&&
        !quitting&&!dragging&&!inSizeMove&&!ScreenHost.IsZoomed(hwnd);
    void PositionChanged()
    {
        if(positionUpdatePending||!CanUpdatePosition)return;
        positionUpdatePending=true;
        // A correction moves the native window again. Wait for the current WPF position event to finish.
        Dispatcher.InvokeAsync(()=>{
            try{if(CanUpdatePosition)UpdatePosition();}
            finally{positionUpdatePending=false;}
        },DispatcherPriority.Background);
    }
    void UpdatePosition()
    {
        ScreenHost.Fit(hwnd);
        var r=ScreenHost.Rect(hwnd);
        S.X=r.X;S.Y=r.Y;
        S.Width=Math.Max(MinWidth,ActualWidth);S.Height=Math.Max(MinHeight,ActualHeight);
        Schedule();
    }
    void Schedule(){debounce.Stop();debounce.Start();}
    void Save()
    {
        debounce.Stop();
        var json=Store.Encode(D);
        writes=writes.ContinueWith(_=>{
            try{store.Write(json);writeError=null;}
            catch(Exception ex){writeError=ex.Message;Dispatcher.InvokeAsync(()=>Notice("写入失败，请检查磁盘空间。\n"+ex.Message));}
        },TaskScheduler.Default);
    }
    public void Reveal(bool manual=true)=>Reveal(manual,DockSide.None);
    void Reveal(bool manual,DockSide edge)
    {
        if(quitting)return;
        if(modal>0){OwnedWindows.OfType<Window>().LastOrDefault()?.Activate();return;}
        var x=S.X;var y=S.Y;
        bool follow=S.Follow&&manual;
        if(!IsShowing&&S.Edge&&!follow&&armedEdges!=DockSide.None&&x.HasValue&&y.HasValue)
            SlideDock(edge==DockSide.None?SlideSide(armedEdges):edge,true);
        else if(!IsShowing)StopDockSlide();

        if(edge==DockSide.None)Hold();
        else hold=0;
        armedEdges=DockSide.None;cursorAtHide=null;
        pointerVisitedDock=false;
        Show();WindowState=WindowState.Normal;
        var p=Forms.Cursor.Position;
        if(follow){x=p.X-24;y=p.Y-20;}
        ScreenHost.Fit(hwnd,x,y);
        pointerVisitedDock|=ScreenHost.Rect(hwnd).Contains(p);
        if(S.Edge)pulse.Interval=dockExitInterval;
        Activate();
    }
    void Toggle(){if(IsShowing)Conceal();else Reveal();}
    void Conceal()
    {
        if(modal>0||!IsShowing)return;
        if(CanUpdatePosition)UpdatePosition();
        ArmEdgeReveal();
        Hold();
        SlideDock(SlideSide(armedEdges),false);
    }
    int EdgePixels(int dips)=>(int)Math.Ceiling(VisualTreeHelper.GetDpi(this).DpiScaleX*dips);
    void ArmEdgeReveal()
    {
        armedEdges=DockSide.None;cursorAtHide=null;
        if(!S.Edge)return;
        var rect=ScreenHost.Rect(hwnd);
        var screen=Forms.Screen.FromRectangle(rect);
        var area=screen.WorkingArea;
        armedEdges=ScreenHost.EdgeOf(rect,area,S.Corners);
        if(armedEdges==DockSide.None)return;

        pulse.Interval=dockWakeInterval;
        if(ScreenHost.TryGetCursorPosition(out var cursor)&&
            ScreenHost.DockedEdgeAt(cursor,rect,area,screen.Bounds,armedEdges,EdgePixels(10))!=DockSide.None)
            cursorAtHide=cursor;
    }
    void Tick()
    {
        UpdateDate();
        UpdateDockVisibility();
    }
    void UpdateDockVisibility()
    {
        if(!S.Edge||(!IsShowing&&armedEdges==DockSide.None))
        {
            if(pulse.Interval!=idleInterval)pulse.Interval=idleInterval;
            return;
        }
        if(InteractionBusy||!ScreenHost.TryGetCursorPosition(out var cursor)||ScreenHost.PrimaryButtonDown)return;
        var rect=ScreenHost.Rect(hwnd);
        var screen=Forms.Screen.FromRectangle(rect);
        var area=screen.WorkingArea;
        bool showing=IsShowing;
        var sides=showing?ScreenHost.EdgeOf(rect,area,S.Corners):armedEdges;
        // The resize border can receive MouseLeave while the cursor is still inside the window.
        var interval=showing?(sides==DockSide.None?idleInterval:dockExitInterval):dockWakeInterval;
        if(pulse.Interval!=interval)pulse.Interval=interval;
        if(sides==DockSide.None)return;

        if(!showing&&!hiding&&(ScreenHost.EdgeOf(rect,area,true)&sides)!=sides)
        {
            rect=ScreenHost.FitToEdge(hwnd,rect,area,sides);
            S.X=rect.X;S.Y=rect.Y;
        }
        var edge=ScreenHost.DockedEdgeAt(cursor,rect,area,screen.Bounds,sides,EdgePixels(10));
        if(showing)
        {
            if(rect.Contains(cursor))pointerVisitedDock=true;
            // Only use the edge strip to enter the window. Once inside, leaving hides it.
            else if(pointerVisitedDock||(edge==DockSide.None&&Ready))Conceal();
            return;
        }
        if(edge==DockSide.None){cursorAtHide=null;return;}
        // A parked cursor cannot reopen the window. Fresh movement can, even if both samples are inside the edge strip.
        if(cursorAtHide is Drawing.Point parked&&
            (hiding||Math.Max(Math.Abs(cursor.X-parked.X),Math.Abs(cursor.Y-parked.Y))<EdgePixels(3)))return;
        if(!S.Dnd||!ScreenHost.Full(hwnd,screen))Reveal(false,edge);
    }
    async void Quit()
    {
        if(quitting)return;
        Save();await writes;
        if(writeError!=null&&!Ask("数据尚未保存。\n"+writeError+"\n仍要退出吗？"))return;
        Shutdown();
    }
    void Shutdown()
    {
        quitting=true;
        updateStop.Cancel();
        StopDockSlide();
        pulse.Stop();debounce.Stop();searchStop?.Cancel();pageStop.Cancel();hover?.Cancel();
        keys.Dispose();mouse.Dispose();tray?.Dispose();Close();Application.Current.Shutdown();
    }
    DateTime shown;
    void UpdateDate()
    {
        var now=DateTime.Today;
        if(now==shown)return;
        shown=now;
        date.Text=now.ToString("M月d日 dddd",CultureInfo.GetCultureInfo("zh-CN"));
        try
        {
            var c=new ChineseLunisolarCalendar();
            int m=c.GetMonth(now),leap=c.GetLeapMonth(c.GetYear(now)),day=c.GetDayOfMonth(now);
            string month=(leap==m?"闰":"")+new[]{"正","二","三","四","五","六","七","八","九","十","十一","腊"}[m-(leap>0&&m>=leap?2:1)];
            string dn=day switch{10=>"初十",20=>"二十",30=>"三十",_=>"初十廿"[day/10].ToString()+"一二三四五六七八九"[day%10-1]};
            date.Text+=" "+month+"月"+dn;
        }catch(ArgumentOutOfRangeException){}
    }
    static Visibility V(bool show)=>show?Visibility.Visible:Visibility.Collapsed;
    static Button Row(string text,bool active,TextAlignment align=TextAlignment.Center)
    {
        var label=new TextBlock{Text=text,TextAlignment=align,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,LineHeight=15,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,VerticalAlignment=VerticalAlignment.Center,Margin=new(4,0,2,0)};
        var box=new Grid();
        box.Children.Add(label);
        var marker=new Border{Width=2,HorizontalAlignment=HorizontalAlignment.Left,Margin=new(1,5,0,5),Visibility=V(active)};
        marker.SetResourceReference(Border.BackgroundProperty,"Accent");
        box.Children.Add(marker);
        var button=new Button{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,Padding=new Thickness(0),
            Content=box,Height=30,Margin=new(0,0,0,1)};
        if(active)button.SetResourceReference(Button.BackgroundProperty,"Line");
        return button;
    }
    Group? displayedGroup;
    Button? selectedGroup,selectedTag;
    void Draw()
    {
        top.Visibility=V(S.TitleBar);date.Visibility=V(S.Date);lens.Visibility=V(S.Lens);menu.Visibility=V(S.Menu);
        groupBar.Visibility=V(S.GroupsBar);tagBar.Visibility=V(S.TagsBar);
        MinWidth=Math.Max(250,S.TagsBar?S.TagWidth+140:250);
        tagBar.Width=S.TagWidth+1;
        selectedGroup=null;
        groups.Children.Clear();UpdateDate();
        foreach(var g in D.Groups)
        {
            var b=new Button{Content=new TextBlock{Text=g.Name,TextTrimming=TextTrimming.CharacterEllipsis,TextAlignment=TextAlignment.Center},
                MinWidth=36,Width=S.AutoGroup?double.NaN:S.GroupWidth,Padding=new(5,0,5,0),Margin=new(0,0,1,0),ToolTip=g.Name};
            groups.Children.Add(b);
            Navigation(b,g,()=>vm.Navigate(g),()=>GroupMenu(g),S.HoverGroup,S.GroupDelay);
        }
        DrawTags();
        ShowPage();
        if(searching)RunSearch();
    }
    void DrawTags()
    {
        displayedGroup=vm.Group;
        selectedTag=null;
        tags.Children.Clear();
        if(displayedGroup is not Group group)return;
        var style=(Style)FindResource("TagButton");
        foreach(var t in group.Tags)
        {
            var b=Row(t.Name,false,S.Align);b.ToolTip=t.Name;
            b.Style=style;
            if(S.AutoTag){b.MinHeight=30;b.Height=double.NaN;}
            tags.Children.Add(b);
            Navigation(b,t,()=>vm.Navigate(group,t),()=>TagMenu(t),S.HoverTag,S.TagDelay);
        }
    }
    void ShowPage()
    {
        var group=vm.Group;
        var page=vm.Page;
        if(displayedGroup!=group)DrawTags();
        if(selectedGroup?.Tag!=group)
        {
            if(selectedGroup!=null)selectedGroup.Background=Brushes.Transparent;
            selectedGroup=groups.Children.OfType<Button>().FirstOrDefault(b=>b.Tag==group);
            if(selectedGroup!=null)
            {
                selectedGroup.SetResourceReference(Button.BackgroundProperty,"Body");
                EnsureVisible(selectedGroup);
            }
        }
        if(selectedTag?.Tag!=page)
        {
            if(selectedTag!=null)SetTagSelected(selectedTag,false);
            selectedTag=tags.Children.OfType<Button>().FirstOrDefault(b=>b.Tag==page);
            if(selectedTag!=null)
            {
                SetTagSelected(selectedTag,true);
                EnsureVisible(selectedTag);
            }
        }
        empty.Visibility=V(page==null||page.Items.Count==0);
        empty.Content=group==null?"＋  新建分组":page==null?"＋  新建标签":"＋  添加快捷方式";
        RenderPage(lastPage!=page?.Id);
    }
    static void SetTagSelected(Button b,bool selected)
    {
        if(selected)b.SetResourceReference(Button.BackgroundProperty,"Line");
        else b.ClearValue(BackgroundProperty);
        ((Grid)b.Content).Children[1].Visibility=V(selected);
    }
    static void EnsureVisible(Button b)
    {
        if(b.IsLoaded)b.BringIntoView();
        else b.Loaded+=BringIntoViewOnLoad;
    }
    static void BringIntoViewOnLoad(object sender,RoutedEventArgs e)
    {
        var b=(Button)sender;
        b.Loaded-=BringIntoViewOnLoad;
        b.BringIntoView();
    }
    Guid? lastPage;
    CancellationTokenSource pageStop=new();
    void RenderPage(bool reset)
    {
        pageStop.Cancel();pageStop.Dispose();pageStop=new();
        tiles.Children.Clear();lastPage=vm.Page?.Id;
        if(reset)scroll.ScrollToTop();
        MoreTiles();
    }
    void MoreTiles()
    {
        if(vm.Page is not Tag t)return;
        double w=Math.Max(73,t.Size+18);
        int columns=t.List?1:Math.Max(1,(int)(scroll.ViewportWidth/w));
        int end=Math.Min(t.Items.Count,columns*(5+(int)((scroll.VerticalOffset+Math.Max(600,scroll.ViewportHeight))/(t.List?t.Size+8:Math.Max(85,t.Size+44)))));
        // ScrollToEnd requests infinity. Pin the current offset before extending the panel.
        if(end>tiles.Children.Count&&scroll.VerticalOffset>0&&scroll.VerticalOffset>=scroll.ScrollableHeight-0.5)
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset);
        while(tiles.Children.Count<end)
        {
            var l=t.Items[tiles.Children.Count];
            var box=new StackPanel{Orientation=t.List?Orientation.Horizontal:Orientation.Vertical,Margin=t.List?new(4,3,0,3):new(0,9,0,0)};
            var icon=new Grid{Width=t.Size,Height=t.Size};
            var placeholder=new TextBlock{Text="◫",FontSize=t.Size*0.7,HorizontalAlignment=HorizontalAlignment.Center};
            placeholder.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            icon.Children.Add(placeholder);
            var image=new Image{Stretch=Stretch.Uniform};
            icon.Children.Add(image);box.Children.Add(icon);
            var name=new TextBlock{Text=l.Name,TextAlignment=t.List?TextAlignment.Left:TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=S.Single?TextWrapping.NoWrap:TextWrapping.Wrap,Margin=t.List?new(9,0,0,0):new(2,6,2,2),
                Width=t.List?Math.Max(30,body.ActualWidth-t.Size-28):w-4};
            box.Children.Add(name);
            var b=new Button{Content=box,Width=t.List?Math.Max(50,body.ActualWidth-6):w,MinHeight=t.List?t.Size+8:Math.Max(85,t.Size+44),Padding=new(0),
                VerticalContentAlignment=t.List?VerticalAlignment.Center:VerticalAlignment.Top,HorizontalContentAlignment=t.List?HorizontalAlignment.Left:HorizontalAlignment.Center};
            if(S.Tips)b.ToolTip=l.Name+"\n"+l.Target+"\n启动 "+l.Count+" 次"+(l.Remark==""?"":"\n"+l.Remark);
            tiles.Children.Add(b);
            LoadIcon(image,l,pageStop.Token);
            Attach(b,l,()=>LinkMenu(l));
            b.Click+=(_,_)=>Launch(l);
        }
    }
    static async void LoadIcon(Image image,Link l,CancellationToken token)
    {
        try
        {
            var icon=await Icons.Get(l,false,token);
            if(icon!=null&&!token.IsCancellationRequested&&image.Parent is Grid panel)
            {image.Source=icon;panel.Children[0].Visibility=Visibility.Hidden;}
        }catch(OperationCanceledException){}
    }
}


