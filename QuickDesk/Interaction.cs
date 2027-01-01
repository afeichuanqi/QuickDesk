using System.Windows.Controls.Primitives;
using System.Windows.Threading;
namespace QuickDesk;
partial class Shell
{
    CancellationTokenSource? hover,searchStop;
    Button? held;
    Point down;
    int clicks;
    Entity? source;
    void Navigation(Button b,Entity item,Action select,Func<ContextMenu> context,bool enabled,int delay)
    {
        Attach(b,item,context);
        void Choose()
        {
            if(item==vm.Group||item==vm.Page)return;
            EndSearch();select();Schedule();
        }
        b.Click+=(_,_)=>Choose();
        if(!enabled)return;
        b.MouseEnter+=async (_,_)=>{
            if(Busy||item==vm.Group||item==vm.Page)return;
            hover?.Cancel();
            hover=new();
            var stop=hover.Token;
            if(delay>0)try{await Task.Delay(delay,stop);}catch(OperationCanceledException){return;}
            if(!stop.IsCancellationRequested&&b.IsMouseOver&&!Busy)Choose();
        };
        b.MouseLeave+=(_,_)=>hover?.Cancel();
    }
    void Attach(Button b,Entity item,Func<ContextMenu> context)
    {
        b.Tag=item;
        b.MouseRightButtonUp+=(_,e)=>{e.Handled=true;OpenMenu(context());};
        b.PreviewMouseLeftButtonDown+=(_,e)=>{
            e.Handled=true;hover?.Cancel();down=e.GetPosition(this);held=b;clicks=e.ClickCount;b.Focus();b.CaptureMouse();
        };
        b.LostMouseCapture+=(_,_)=>{if(held==b)held=null;};
        b.PreviewMouseMove+=(_,e)=>{
            if(held!=b||e.LeftButton!=MouseButtonState.Pressed)return;
            var diff=e.GetPosition(this)-down;
            if(Math.Abs(diff.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(diff.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            held=null;b.ReleaseMouseCapture();dragging=true;source=item;
            try{DragDrop.DoDragDrop(b,new DataObject("QuickDesk.Internal",item.Id.ToString()),DragDropEffects.Move);}
            finally{dragging=false;source=null;Hold();}
        };
        b.PreviewMouseLeftButtonUp+=(_,e)=>{
            if(held!=b)return;
            e.Handled=true;held=null;b.ReleaseMouseCapture();
            var pos=e.GetPosition(b);
            if(!new Rect(b.RenderSize).Contains(pos))return;
            if(item is Link link){if(clicks==(S.Double?2:1))Launch(link);}
            else b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        };
    }
    static Entity? Target(DependencyObject? obj)
    {
        while(obj is Visual v)
        {
            if(v is Button{Tag:Entity t})return t;
            obj=VisualTreeHelper.GetParent(v);
        }
        return null;
    }
    void DragOverDesk(object sender,DragEventArgs e)
    {
        Hold();hover?.Cancel();
        var target=Target(e.OriginalSource as DependencyObject);
        e.Effects=source switch
        {
            Group when target is Group=>DragDropEffects.Move,
            QuickDesk.Tag when target is QuickDesk.Tag or Group=>DragDropEffects.Move,
            Link when target is QuickDesk.Tag or Link||body.IsMouseOver=>DragDropEffects.Move,
            null when !loading&&(target is QuickDesk.Tag||vm.Page!=null)=>ShellDrop.Effect(e.Data,e.AllowedEffects),
            _=>DragDropEffects.None
        };
        e.Handled=true;
        if(tagBar.IsMouseOver)
        {
            double y=e.GetPosition(tagScroll).Y;
            if(y<16)tagScroll.LineUp();else if(y>tagScroll.ActualHeight-16)tagScroll.LineDown();
        }
    }
    void DropOnDesk(object sender,DragEventArgs e)
    {
        e.Handled=true;
        var target=Target(e.OriginalSource as DependencyObject);
        if(source==null)
        {
            e.Effects=DragDropEffects.None;
            if(loading||(target as Tag??vm.Page) is not Tag page)return;
            var effect=ShellDrop.Effect(e.Data,e.AllowedEffects);
            if(effect==DragDropEffects.None)return;
            try
            {
                var paths=ShellDrop.Read(e.Data);
                if(paths.Length==0)return;
                e.Effects=effect;
                Import(page,paths);
            }
            catch(Exception ex){Notice("无法读取拖入的项目。\n"+ex.Message);}
            return;
        }
        if(target==source)return;
        switch(source)
        {
            case Group g when target is Group to:Reorder(D.Groups,g,D.Groups.IndexOf(to));break;
            case Tag t when target is Group dest:MoveTag(t,dest);break;
            case Tag t when target is Tag to:Reorder(vm.Group!.Tags,t,vm.Group.Tags.IndexOf(to));break;
            case Link l when target is Tag dest:MoveLink(l,dest);break;
            case Link l when vm.Page is Tag page&&target is Link to:Reorder(page.Items,l,page.Items.IndexOf(to));break;
            case Link l when vm.Page is Tag page&&body.IsMouseOver:Reorder(page.Items,l,page.Items.Count);break;
        }
    }
    void Reorder<T>(List<T> list,T item,int index)
    {
        Desk.Move(list,list,item,index);
        Changed();
    }
    void MoveTag(Tag t,Group dest)
    {
        var from=D.Groups.First(g=>g.Tags.Contains(t));
        if(from==dest)return;
        Desk.Move(from.Tags,dest.Tags,t,dest.Tags.Count);
        dest.Active=t.Id;D.Active=dest.Id;Changed();
    }
    void MoveLink(Link l,Tag dest)
    {
        var from=D.Pages.First(t=>t.Items.Contains(l));
        if(from==dest)return;
        Desk.Move(from.Items,dest.Items,l,dest.Items.Count);Changed();
    }
    void Changed()
    {
        D.Normalize();vm.Change(D);Save();
    }
    async void Import(Tag page,string[] paths)
    {
        if(loading)return;
        loading=true;
        try
        {
            var old=page.Items.ToArray();
            var result=await Task.Run(()=>ImportResult.Scan(paths,old));
            if(!D.Pages.Contains(page))return;
            page.Items.AddRange(result.Added);
            Changed();
            if(paths.Length>1||result.Added.Count==0)Notice($"成功 {result.Added.Count} 项，重复 {result.Duplicates.Count} 项，失败 {result.Failed.Count} 项。\n"+
                string.Join("\n",result.Duplicates.Select(v=>"重复 · "+v).Concat(result.Failed).Take(15)));
        }
        finally{loading=false;Hold();}
    }
    async void Launch(Link l,bool admin=false)
    {
        if(launching)return;
        launching=true;
        try
        {
            await Task.Run(()=>{using var process=Process.Start(l.Command(admin));});
            if(S.Count&&D.Links.Contains(l)){l.Count++;Save();}
            if(S.After)Conceal();
        }
        catch(Exception ex)
        {
            if(!IsShowing)Reveal(false);
            if(D.Links.Contains(l))
            {
                if(Ask("无法打开 "+l.Name+"\n"+ex.Message+"\n是否编辑并重新定位？"))Edit(D.Pages.First(t=>t.Items.Contains(l)),l);
            }
            else Notice("无法打开 "+l.Name+"\n"+ex.Message);
        }
        finally{launching=false;Hold();}
    }
    void Search()
    {
        if(!IsShowing)Reveal();else Activate();
        searchRow.Visibility=Visibility.Visible;
        query.Focus();query.SelectAll();
    }
    void EndSearch()
    {
        searchRow.Visibility=Visibility.Collapsed;
        query.Clear();searchStop?.Cancel();searching=false;
        findPanel.Visibility=Visibility.Collapsed;
        results.ItemsSource=null;
    }
    void SearchKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter&&results.SelectedItem is Hit hit){e.Handled=true;Launch(hit.Item);}
        if(e.Key is Key.Up or Key.Down&&results.Items.Count>0)
        {
            e.Handled=true;
            results.SelectedIndex=Math.Clamp(results.SelectedIndex+(e.Key==Key.Down?1:-1),0,results.Items.Count-1);
            results.ScrollIntoView(results.SelectedItem);
        }
    }
    async void RunSearch()
    {
        searchStop?.Cancel();
        var q=query.Text.Trim();
        searching=q.Length>0;
        findPanel.Visibility=V(searching);
        results.ItemsSource=null;
        if(!searching)return;
        searchStop=new();
        var cancel=searchStop.Token;
        status.Text="正在搜索…";
        try
        {
            await Task.Delay(95,cancel);
            var all=D.All().ToArray();
            var limit=S.Limit;
            var local=await Task.Run(()=>Finder.Local(all,q,limit,cancel),cancel);
            cancel.ThrowIfCancellationRequested();
            results.ItemsSource=local;
            results.SelectedIndex=local.Length>0?0:-1;
            status.Text=local.Length==0?"没有匹配的快捷方式":$"本地 {local.Length} 项";
            if(!S.Everything)return;
            status.Text+=" · 正在查询 Everything…";
            var external=await Task.Run(()=>Finder.External(q,all,cancel),cancel);
            cancel.ThrowIfCancellationRequested();
            if(external.Length>0)external[0]=external[0] with {Divider=Visibility.Visible};
            int index=results.SelectedIndex;
            results.ItemsSource=local.Concat(external).ToArray();
            if(results.Items.Count>0)results.SelectedIndex=Math.Max(0,index);
            status.Text=results.Items.Count==0?"没有匹配结果":$"本地 {local.Length} 项 · Everything {external.Length} 项";
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!cancel.IsCancellationRequested)status.Text=ex.Message;}
    }
    void ResultIcon(object sender,RoutedEventArgs e)=>UpdateResult((Image)sender);
    void ResultChanged(object sender,DependencyPropertyChangedEventArgs e)=>UpdateResult((Image)sender);
    async void UpdateResult(Image image)
    {
        if(image.DataContext is not Hit h||image.Parent is not Grid box)return;
        image.Source=null;box.Children[0].Visibility=Visibility.Visible;
        var icon=await Icons.Get(h.Item);
        if(icon!=null&&ReferenceEquals(image.DataContext,h)){image.Source=icon;box.Children[0].Visibility=Visibility.Hidden;}
    }
}

