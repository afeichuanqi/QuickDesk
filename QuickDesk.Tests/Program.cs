using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using QuickDesk;
using Rect=System.Drawing.Rectangle;

partial class Program
{
    static int checks;
    static string output="";
    static void Check(bool result,string text)
    {
        if(!result)throw new Exception("FAIL "+text);
        Console.WriteLine($"PASS {++checks} {text}");
    }
    static bool Throws(Action a)
    {
        try{a();return false;}catch{return true;}
    }
    [STAThread] static int Main(string[] args)
    {
        if(args is ["--probe",var path]){File.WriteAllText(path,"OK");return 0;}
        if(args is ["--published",var exe])return Published.Run(Path.GetFullPath(exe));
        if(args is ["--check-release"])return CheckLiveRelease().GetAwaiter().GetResult();
        if(args is ["--check-start-app",var appId])return CheckStartApp(appId);
        output=Path.GetFullPath("artifacts/verification");
        Directory.CreateDirectory(output);
        Product.Root=Directory.CreateTempSubdirectory("QuickDesk_").FullName;
        Console.WriteLine("Temporary data "+Product.Root);
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
        var app=new App(false);
        app.InitializeComponent();
        App.Theme("system");
        try
        {
            Task.Run(UpdateTests).GetAwaiter().GetResult();
            DropTests();
            Data();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            Screens();
            Console.WriteLine($"All {checks} checks passed");
            return 0;
        }
        catch(Exception e){Console.WriteLine(e);return 1;}
    }
    static void Data()
    {
        var store=new Store();
        var d=store.Load();
        Check(d.Pages.Single().Items.Count==0&&d.Settings.Size==32,"empty page");
        Check(d.Settings.Theme=="system","new profile follows Windows");
        d.Settings.Theme="dark.xml";
        Check(Store.Decode(JsonSerializer.Serialize(d)).Settings.Theme=="system","legacy default follows Windows");
        d.Settings.Theme="light.xml";
        Check(Store.Decode(JsonSerializer.Serialize(d)).Settings.Theme=="light","legacy light choice retained");
        d.Settings.Theme="dark";
        Check(Store.Decode(Store.Encode(d)).Settings.Theme=="dark","explicit dark choice retained");
        var first=d.Current!;
        var a=first.Current!;
        var b=d.NewTag(first,"常用");
        var second=d.NewGroup("开发工具");
        var c=d.NewTag(second,"易语言");
        string dir=Directory.CreateDirectory(Path.Combine(Product.Root,"中文 目录")).FullName;
        string file=Path.Combine(dir,"文档 1.txt");File.WriteAllText(file,"hello");
        string lnk=Path.Combine(dir,"测试 链接.lnk");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic shortcut=shell.CreateShortcut(lnk);
        shortcut.TargetPath=Environment.ProcessPath;
        shortcut.WorkingDirectory=dir;
        const string shortcutArgs="--probe \"链接运行.txt\"";
        shortcut.Arguments=shortcutArgs;
        shortcut.Save();

        var folderShortcut=Path.Combine(dir,"目录快捷方式.lnk");
        dynamic folderLink=shell.CreateShortcut(folderShortcut);
        folderLink.TargetPath=dir;
        folderLink.Save();
        var brokenShortcut=Path.Combine(dir,"无效快捷方式.lnk");
        dynamic brokenLink=shell.CreateShortcut(brokenShortcut);
        brokenLink.TargetPath=Path.Combine(dir,"missing.exe");
        brokenLink.Save();
        var urlShortcut=Path.Combine(dir,"网页快捷方式.url");
        const string url="https://example.test/page";
        File.WriteAllText(urlShortcut,"[InternetShortcut]\r\nURL="+url+"\r\n");

        var batch=Task.Run(()=>ImportResult.Scan([file,dir,lnk,file,urlShortcut,url,brokenShortcut],[])).GetAwaiter().GetResult();
        Check(batch.Added.Count==4&&batch.Duplicates.SequenceEqual([file,url])&&batch.Failed.Count==1&&batch.Failed[0].StartsWith(brokenShortcut),"batch imports targets and reports duplicates and broken shortcuts");
        var imported=batch.Added[2];
        Check(imported.Name=="测试 链接"&&imported.Target==Environment.ProcessPath&&imported.Args==shortcutArgs&&imported.Work==dir,"shortcut keeps name, real target, arguments and working directory");
        Check(batch.Added[3].Kind==Kind.Url&&batch.Added[3].Target==url,"Internet shortcut saves the website URL");
        var folderImport=ImportResult.Scan([folderShortcut,dir],[]);
        Check(folderImport.Added.Single().Target==dir&&folderImport.Duplicates.SequenceEqual([dir]),"folder shortcut saves the real folder and deduplicates against its path");
        Check(ImportResult.Scan([lnk,Environment.ProcessPath!],[imported]).Added.Single().Args=="","same executable can be added with distinct arguments");
        a.Items.AddRange(batch.Added);
        var link=new Link{Name="计算器",Target="calc",Kind=Kind.System,Count=5};
        a.Items.Add(link);
        var local=a.Items[0];
        local.Work=dir;local.Args="\"中文 参数\"";local.Icon=Environment.ProcessPath!;
        Check(local.Command().Arguments==local.Args&&local.Command().WorkingDirectory==dir&&local.Command().FileName==file,"path / work / args");
        Check(Product.Actions.Count==5&&link.Command().FileName.EndsWith("calc.exe")&&!Product.Web("file:///c:/bad"),"system actions and URL allow-list");
        Desk.Move(first.Tags,second.Tags,a,0);
        Desk.Move(a.Items,a.Items,link,0);
        second.Active=a.Id;d.Normalize();
        d.Style(a,48,true);
        Check(b.Size==32&&!c.List&&a.List,"page-only view");
        store.Save(d);
        var loaded=store.Load();
        Check(loaded.Current!.Current!.Items[0].Id==link.Id&&loaded.Links.First().Count==5&&loaded.Groups.First().Current!.Id==b.Id,"order, count, parents, selection after reload");
        d.Style(null,24,false);
        Check(d.NewTag(first,"新建").Size==24&&d.Pages.All(t=>t.Size==24&&!t.List),"global style and new page");
        string backup=store.Backup(d);
        var another=Link.Local(@"Z:\Test\target.exe");a.Items.Add(another);
        var env=Link.Local(@"%SystemRoot%\explorer.exe");a.Items.Add(env);
        d.ConvertPaths(true);
        Check(!Path.IsPathRooted(local.Target)&&Product.Resolve(local.Work)==dir&&local.Actual()==file&&Product.Resolve(local.Icon)==Environment.ProcessPath&&another.Target.StartsWith("Z:")&&env.Target.Contains('%'),"relative paths, cross volume and variables");
        d.ConvertPaths(false);
        Check(local.Target==file&&local.Work==dir&&local.Args=="\"中文 参数\""&&link.Target=="calc","absolute conversion preserves args");
        a.Items.Clear();store.Save(d);
        Check(File.ReadAllText(file)=="hello"&&File.Exists(lnk),"clear preserves source");
        File.Delete(lnk);
        using(var p=Process.Start(loaded.Links.Single(l=>l.Id==imported.Id).Command()))p?.WaitForExit(5000);
        Check(SpinWait.SpinUntil(()=>File.Exists(Path.Combine(dir,"链接运行.txt")),5000),"reloaded shortcut launches with arguments and working directory after original is deleted");
        d=Store.Decode(File.ReadAllText(backup));store.Save(d);
        var saved=Store.Encode(d);
        Check(Throws(()=>Store.Decode("{}"))&&Throws(()=>Store.Decode(saved.Replace("\"Schema\":1","\"Schema\":9"))),"invalid backup rejected");
        d.Active=Guid.NewGuid();
        Check(Throws(()=>store.Save(d))&&Store.Encode(store.Load())==saved,"invalid reference rejected before write");
        d=store.Load();
        var custom=d.Links.Single(l=>l.Icon!="");
        Check(Icons.Get(custom,true).GetAwaiter().GetResult()!=null,"extract custom icon");
        var obsolete=Link.Local(Product.SystemPath("cmd.exe"));
        Icons.Get(obsolete,true).GetAwaiter().GetResult();
        store.Compact();
        Check(Icons.Trim(d.Links)==1&&Store.Encode(store.Load())==saved&&File.Exists(custom.Icon),"clean orphan cache + VACUUM");
        var all=d.All().ToArray();
        foreach(string query in new[]{"计算器","jisuanqi","jsq","开发工具","EXAMPLE.TEST","中文 目录"})
            Check(Finder.Local(all,query,0,default).Length>0,"search "+query);
        Check(Finder.Local(all,"开发工具",2,default).Length==2,"limit");
        Check(Finder.MergeExternal([file,file,dir,imported.Target,obsolete.Target],all).Single().Item.Target==obsolete.Target,"external dedup");
        Check(Throws(()=>Finder.External("test",all,default).GetAwaiter().GetResult()),"missing Everything CLI");
        Check(Throws(()=>Link.Local(Path.Combine(dir,"bad")).Command()),"missing launch target");
        var extra=Enumerable.Range(0,10000).Select(i=>new Hit(first,b,new Link{Name="工具"+i,Target="C:\\Tools\\"+i})).ToArray();
        var sw=Stopwatch.StartNew();
        Check(Finder.Local(extra,"gj",0,default).Length==10000,"10k pinyin "+sw.ElapsedMilliseconds+" ms");
        Check(Throws(()=>Finder.Local(extra,"q",1,new CancellationToken(true))),"cancel stale query");
        var area=new Rect(-1920,0,1920,1080);
        Check(ScreenHost.EdgeOf(new(-1920,0,419,570),area,false)==DockSide.None&&
            ScreenHost.EdgeOf(new(-1920,0,419,570),area,true)==(DockSide.Left|DockSide.Top)&&
            ScreenHost.EdgeOf(new(-420,25,419,570),area,false)==DockSide.Right,"corner + negative screen geometry");
        var options=new Options{Hidden=true,NoTray=true,Edge=false,SearchKey="",ToggleKey="",Pin=false};
        foreach(var prop in typeof(Options).GetProperties().Where(p=>p.PropertyType==typeof(bool)))prop.SetValue(options,!(bool)prop.GetValue(options)!);
        options.GroupDelay=500;options.TagDelay=20;options.Limit=10;options.Theme="light";options.Align=TextAlignment.Right;
        d.Settings=options;store.Save(d);
        Check(Store.Encode(store.Load())==Store.Encode(d),"settings round trip");
    }
    static IEnumerable<T> Visuals<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T value)yield return value;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var item in Visuals<T>(VisualTreeHelper.GetChild(root,i)))yield return item;
    }
    static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    static void Pump(int ms=50)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
    static void Snap(FrameworkElement view,string file,double scale=1)
    {
        view.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth*scale),(int)Math.Ceiling(view.ActualHeight*scale),scale*96,scale*96,PixelFormats.Pbgra32);
        bmp.Render(view);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
        using var stream=File.Create(Path.Combine(output,file+".png"));png.Save(stream);
    }
    static void Screens()
    {
        var d=Desk.Fresh();var g=d.Current!;var page=g.Current!;
        page.Name="聊天";
        foreach(var t in new[]{"远程工具","办公","抓包/浏览器","数据库","项目","下载","音乐","图形工具"})d.NewTag(g,t);
        g.Active=page.Id;
        foreach(var name in new[]{"开发工具","AI","护眼","串流"})d.NewTag(d.NewGroup(name),"易语言");
        d.Active=g.Id;
        foreach(string file in new[]{"notepad.exe","cmd.exe","calc.exe","Taskmgr.exe","control.exe","mspaint.exe","mstsc.exe","charmap.exe","regedit.exe","winver.exe","mmc.exe","msinfo32.exe","WindowsPowerShell\\v1.0\\powershell.exe"})
            page.Items.Add(Link.Local(Product.SystemPath(file)));
        d.Settings.Pin=false;d.Settings.NoTray=true;d.Settings.SearchKey=d.Settings.ToggleKey="";
        var store=new Store();
        var main=new Shell(store,d);
        main.Start();Pump(600);
        Check(main.IsVisible&&main.tiles.Children.Count==13,"WPF rendered 13 tiles");
        var xy=main.tiles.Children.Cast<Button>().Select(b=>b.TranslatePoint(default,main)).ToArray();
        Check(xy[0].Y==xy[3].Y&&xy[4].Y>xy[3].Y&&xy[4].X==xy[0].X,"four columns");
        Snap(main,"01-main");Snap(main,"main-150",1.5);Snap(main,"main-200",2);
        var menu=main.MainMenu();var tags=main.TagMenu(page);
        var badge=((Grid)menu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,"更新")).Icon).Children[1];
        Check(main.updateDot.Visibility==Visibility.Collapsed&&badge.Visibility==Visibility.Collapsed,"no update badge before check");
        main.ShowRelease(Updates.Parse("v99.0.0"));Pump();
        Check(main.updateDot.IsVisible&&badge.Visibility==Visibility.Visible,"new release updates both badges on existing menus");
        main.ShowRelease(Updates.Parse(Product.Version.ToString()));Pump();
        Check(!main.updateDot.IsVisible&&badge.Visibility==Visibility.Collapsed,"current version clears both badges");
        string Names(ContextMenu m)=>string.Join("|",m.Items.OfType<MenuItem>().Select(x=>x.Header));
        Check(Names(menu)=="隐藏/显示标题栏|隐藏/显示分组|隐藏/显示标签|转换到绝对路径|转换到相对路径|快捷键管理|设置|重建所有图标|清理存储碎片|统一图标大小|统一查看方式|更新|帮助说明|关闭","14 main commands");
        Check(Names(tags)=="新建标签|重命名|删除标签|移动到|上移|下移|添加文件|添加文件夹|添加网址|添加系统功能|图标大小|查看方式|刷新本页图标|清空本页应用","14 tag commands");
        Check(tags.Items.OfType<MenuItem>().ElementAt(3).Items.Count==4&&!tags.Items.OfType<MenuItem>().ElementAt(4).IsEnabled&&menu.Items.OfType<MenuItem>().ElementAt(9).Items.Count==5,"move targets + ordering + sizes");
        foreach(var (m,name) in new[]{(menu,"02-menu"),(tags,"03-tag"),(main.GroupMenu(null),"04-group")})
        {
            m.PlacementTarget=main;m.Placement=PlacementMode.Center;m.IsOpen=true;Pump();
            Snap(m,name);m.IsOpen=false;
        }
        d.Settings.Pin=true;d.Settings.NoTray=false;d.Settings.ToggleKey=new Options().ToggleKey;d.Settings.SearchKey=new Options().SearchKey;
        var dialog=main.BuildSettings(false);
        d.Settings.Pin=false;d.Settings.NoTray=true;d.Settings.SearchKey=d.Settings.ToggleKey="";
        dialog.Show();Pump();
        var check=Visuals<CheckBox>(dialog).ToList();
        Check(check.Count==9&&check[0].IsChecked==false,"9 general options, startup off");
        Snap(dialog,"05-general");check[1].IsChecked=true;
        void Select(int index)
        {
            var nav=Visuals<Button>(dialog).Where(b=>b.Content is Grid).ToList();
            Click(nav[index]);Pump();
        }
        Select(1);Snap(dialog,"06-actions");
        Check(Visuals<CheckBox>(dialog).Count()==10&&Visuals<TextBox>(dialog).Count()==5,"action controls");
        Select(2);Snap(dialog,"07-appearance");
        Check(Visuals<CheckBox>(dialog).Count()==10,"appearance controls");
        var theme=Visuals<ComboBox>(dialog).Single();
        Check(theme.SelectedValue as string=="system","default theme selection");
        string original=main.surface.Background.ToString();
        theme.SelectedValue="light";Pump();
        Check(main.surface.Background.ToString()=="#FFFAFAFA"&&dialog.Background.ToString()=="#FFFAFAFA"&&
            ((Button)main.tags.Children[0]).Background.ToString()=="#FFCCD9E5","light preview including selected tab");
        theme.SelectedValue="dark";Pump();
        Check(main.surface.Background.ToString()=="#FF3B3B3B"&&dialog.Background.ToString()=="#FF3B3B3B","dark preview");
        if(original=="#FF3B3B3B")theme.SelectedValue="light";
        dialog.Close();Check(!d.Settings.Hidden,"cancel across tabs");
        Check(main.surface.Background.ToString()==original&&d.Settings.Theme=="system","cancel restores theme");
        var h=new WindowInteropHelper(main).Handle;
        using var keys=new HotKeys(h);
        string combo="Ctrl + Shift + F22";
        keys.Apply([(combo,()=>{})]);
        Check(Throws(()=>keys.Apply([(combo,()=>{}),(combo,()=>{})]))&&Throws(()=>HotKeys.Parse("F999")),"hotkey conflict and invalid binding");
        var another=new Window();
        using var rival=new HotKeys(new WindowInteropHelper(another).EnsureHandle());
        Check(Throws(()=>rival.Apply([(combo,()=>{})])),"old binding retained");
        keys.Dispose();rival.Apply([(combo,()=>{})]);rival.Dispose();
        Check(true,"re-register released hotkey");
        another.Close();
        main.query.Text="cmd";main.query.Text="taskmgr";Pump(400);
        Check(main.results.Items.Count==1&&((Hit)main.results.Items[0]).Item.Name=="Taskmgr.exe","latest search wins");
        main.query.Clear();Pump();
        Check(main.findPanel.Visibility==Visibility.Collapsed,"restore page after search");
        dialog=main.BuildSettings(false);
        dialog.Loaded+=(_,_)=>dialog.Dispatcher.InvokeAsync(()=>{
            Visuals<CheckBox>(dialog).ElementAt(1).IsChecked=true;
            Select(1);
            Visuals<TextBox>(dialog).ElementAt(2).Text="11";
            Select(2);
            Visuals<ComboBox>(dialog).Single().SelectedValue="light";
            Click(Visuals<Button>(dialog).Single(b=>b.Content as string=="确定"));
        });
        Check(dialog.ShowDialog()==true,"settings OK");
        var persisted=store.Load();
        Check(persisted.Settings.Hidden&&persisted.Settings.Limit==11&&persisted.Settings.Theme=="light"&&
            main.surface.Background.ToString()=="#FFFAFAFA","three tabs persisted together and light theme applied");
        Snap(main,"light");
        var big=persisted.Current!.Current!;
        for(int i=0;i<10000;i++)big.Items.Add(new Link{Name="工具"+i,Target=Environment.ProcessPath!});
        var large=new Shell(store,persisted);large.Start();large.Reveal(false);Pump();
        int before=large.tiles.Children.Count;
        Console.WriteLine($"Before {before} offset {large.scroll.VerticalOffset} max {large.scroll.ScrollableHeight}");
        large.scroll.ScrollToEnd();Pump(200);
        Console.WriteLine($"After {large.tiles.Children.Count} offset {large.scroll.VerticalOffset} max {large.scroll.ScrollableHeight}");
        Check(before<100&&large.tiles.Children.Count>before&&large.tiles.Children.Count<200,"10k page incremental scrolling");
        large.Hide();
        main.Hide();
    }
}
