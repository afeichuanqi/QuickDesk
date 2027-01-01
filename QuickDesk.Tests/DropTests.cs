using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using QuickDesk;
using ComData=System.Runtime.InteropServices.ComTypes.IDataObject;

partial class Program
{
    [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr context,in Guid handler,in Guid iid,out ComData data);
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
    static extern void SHCreateItemFromParsingName(string name,IntPtr context,in Guid iid,out IShellItem item);

    static void DropTests()
    {
        var files=new DataObject(DataFormats.FileDrop,new[]{Environment.ProcessPath!});
        Check(ShellDrop.Read(files).Single()==Environment.ProcessPath&&
            ShellDrop.Effect(files,DragDropEffects.All)==DragDropEffects.Copy,"normal file drops still copy");
        var web=new DataObject(DataFormats.UnicodeText," https://example.com/ ");
        Check(ShellDrop.Read(web).Single()=="https://example.com/"&&
            ShellDrop.Effect(web,DragDropEffects.Move)==DragDropEffects.None,"URL drops trim text and never move the source");
        var app=new DataObject("Shell IDList Array",new MemoryStream());
        Check(ShellDrop.Effect(app,DragDropEffects.Link)==DragDropEffects.Link,"link-only Start menu drag is accepted");
    }

    // Exercise the installed app's real shell data object without starting the app.
    static int CheckStartApp(string id)
    {
        Product.Root=Directory.CreateTempSubdirectory("QD_drop_").FullName;
        SHCreateItemFromParsingName(Product.AppPrefix+id,0,typeof(IShellItem).GUID,out var item);
        item.BindToHandler(0,new Guid("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4"),typeof(ComData).GUID,out var native);
        try
        {
            var data=new DataObject(native);
            Check(ShellDrop.Effect(data,DragDropEffects.Link)==DragDropEffects.Link,"accepted shell drag");
            var paths=ShellDrop.Read(data);
            var result=Task.Run(()=>ImportResult.Scan(paths,[])).GetAwaiter().GetResult();
            Check(result.Added.Count==1,"resolve Start app "+string.Join(", ",result.Failed));
            var link=result.Added.Single();
            Console.WriteLine($"{link.Name} -> {link.Target} ({link.Kind})");
            var desk=Desk.Fresh();
            desk.Pages.First().Items.Add(link);
            var saved=Store.Decode(Store.Encode(desk)).Links.Single();
            Check(saved.Command().FileName!=""&&ImportResult.Scan(paths,[saved]).Duplicates.Count==1,"persistent launch command and duplicate detection");
            Check(Task.Run(()=>Icons.Get(saved,true)).GetAwaiter().GetResult()!=null,"application icon");
            CheckDropEvents(data,link);
            return 0;
        }
        finally{Marshal.ReleaseComObject(native);Marshal.ReleaseComObject(item);}
    }

    static void CheckDropEvents(IDataObject data,Link expected)
    {
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
        var app=new App(false);
        app.InitializeComponent();
        App.Theme("system");
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var store=new Store();
        var desk=Desk.Fresh();
        var window=new Shell(store,desk);
        // WPF exposes drag events but no public DragEventArgs constructor.
        foreach(var routedEvent in new[]{DragDrop.DragEnterEvent,DragDrop.DragOverEvent,DragDrop.DropEvent})
        {
            var args=(DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),BindingFlags.Instance|BindingFlags.NonPublic,
                null,[data,DragDropKeyStates.LeftMouseButton,DragDropEffects.Link,window.body,new Point()],null)!;
            args.RoutedEvent=routedEvent;
            window.body.RaiseEvent(args);
            Check(args.Handled&&args.Effects==DragDropEffects.Link,routedEvent.Name+" accepts the Start item");
        }
        var timeout=System.Diagnostics.Stopwatch.StartNew();
        while(!desk.Links.Any()&&timeout.ElapsedMilliseconds<5000)Pump();
        Check(desk.Links.Single().Target==expected.Target&&window.tiles.Children.Count==1,"drop adds one visible tile");
        while(!File.Exists(store.FileName)&&timeout.ElapsedMilliseconds<5000)Pump();
        Pump(150);
        Check(store.Load().Links.Single().Target==expected.Target,"dropped item saved in isolated profile");
    }
}
