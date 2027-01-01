using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
[assembly:System.Runtime.CompilerServices.InternalsVisibleTo("QuickDesk.Tests")]
namespace QuickDesk;

public partial class App : Application
{
    readonly bool startShell;
    public App():this(true) {}
    internal App(bool startShell)=>this.startShell=startShell;
    Mutex? single;
    EventWaitHandle? wake;
    RegisteredWaitHandle? listener;
    static bool? appliedLight;
    static bool SystemUsesLightTheme()
    {
        try
        {
            const string key=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            return Registry.GetValue(key,"AppsUseLightTheme",1) is not 0;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return true;
        }
    }
    internal static void Theme(string mode)
    {
        bool light=mode switch{"light"=>true,"dark"=>false,_=>SystemUsesLightTheme()};
        if(appliedLight==light)return;
        void Set(string key,string dark,string white)
        {
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(light?white:dark));
            brush.Freeze();
            Current.Resources[key]=brush;
        }
        Set("Body","#3B3B3B","#FAFAFA");
        Set("Bar","#2E2E2E","#E4E8EC");
        Set("MenuBg","#3F3F3F","#FFFFFF");
        Set("Line","#5B5B5B","#CCD9E5");
        Set("Hover","#505050","#DFECF6");
        Set("Input","#2B2B2B","#FFFFFF");
        Set("Ink","#F6F6F6","#242A31");
        Set("Muted","#94A1AF","#556779");
        Set("Blue","#42A9EE","#0066B0");
        Set("Accent","#0072C9","#0072C9");
        appliedLight=light;
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(!startShell)return;
        try
        {
            SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
            if(File.Exists(Path.Combine(AppContext.BaseDirectory,"portable.flag")))
                Product.Root=Path.Combine(AppContext.BaseDirectory,"Data");
            if(e.Args is ["--data",var dir]) Product.Root=Path.GetFullPath(dir);
            string id=Product.Name+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Product.Root).ToUpperInvariant())));
            single=new Mutex(false,@"Local\"+id,out bool first);
            wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\"+id+"Wake");
            if(!first){wake.Set();Shutdown();return;}
            var store=new Store();
            Desk data;
            try{data=store.Load();}
            catch(Exception ex)
            {
                if(MessageBox.Show("配置读取失败，保留原文件。\n"+ex.Message+"\n是否选择 JSON 备份恢复？",Product.Name,MessageBoxButton.YesNo)!=MessageBoxResult.Yes){Shutdown();return;}
                var picker=new OpenFileDialog{Filter="QuickDesk|*.json",InitialDirectory=store.Backups};
                if(picker.ShowDialog()!=true){Shutdown();return;}
                data=Store.Decode(File.ReadAllText(picker.FileName));
                string dest=store.FileName+"."+DateTime.Now.Ticks+".damaged";
                foreach(string suffix in new[]{"","-journal","-wal","-shm"})
                    if(File.Exists(store.FileName+suffix))File.Move(store.FileName+suffix,dest+suffix);
                store.Save(data);
            }
            Theme(data.Settings.Theme);
            var shell=new Shell(store,data);
            MainWindow=shell;
            listener=ThreadPool.RegisterWaitForSingleObject(wake,(_,_)=>Dispatcher.InvokeAsync(()=>shell.Reveal()),null,-1,false);
            shell.Start();
            shell.WatchUpdates();
        }
        catch(Exception ex){MessageBox.Show(ex.Message,Product.Name);Shutdown(1);}
    }
    protected override void OnExit(ExitEventArgs e)
    {
        listener?.Unregister(null);
        wake?.Dispose();
        single?.Dispose();
        base.OnExit(e);
    }
}
