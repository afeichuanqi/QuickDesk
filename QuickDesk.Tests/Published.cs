using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using QuickDesk;

static class Published
{
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    static AutomationElement? Find(AutomationElement parent,string name)
        =>parent.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,name));
    static void Invoke(AutomationElement element)=>((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    static void Wait(Func<bool> ready,string message)
    {
        if(!SpinWait.SpinUntil(ready,5000))throw new Exception(message);
        Console.WriteLine("PASS "+message);
    }
    public static int Run(string exe)
    {
        Product.Root=Directory.CreateTempSubdirectory("QD_publish_").FullName;
        Console.WriteLine(Product.Root);
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
        var store=new Store();
        var d=Desk.Fresh();
        d.Settings=new Options{Hidden=true,NoTray=true,Pin=false,Edge=false,SearchKey="",ToggleKey=""};
        store.Save(d);
        Process Start()=>Process.Start(new ProcessStartInfo(exe){UseShellExecute=false,ArgumentList={"--data",Product.Root}})!;
        using var main=Start();
        try
        {
            main.WaitForInputIdle(5000);
            Thread.Sleep(400);
            // An input method can create its own visible window in the same process.
            var shellCondition=new AndCondition(
                new PropertyCondition(AutomationElement.ProcessIdProperty,main.Id),
                new PropertyCondition(AutomationElement.NameProperty,Product.Name),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Window));
            IntPtr ShellHandle()=>AutomationElement.RootElement.FindFirst(TreeScope.Children,shellCondition)?.Current.NativeWindowHandle??0;
            Wait(()=>!main.HasExited&&ShellHandle()==0,"hidden startup, no tray or keys");
            IntPtr Wake()
            {
                using var second=Start();
                Wait(()=>second.HasExited&&second.ExitCode==0,"second process exited");
                IntPtr handle=0;
                Wait(()=>{handle=ShellHandle();return handle!=0&&IsWindowVisible(handle);},"same PID visible");
                return handle;
            }
            var window=Wake();
            PostMessage(window,0x10,0,0);
            Wait(()=>!IsWindowVisible(window)&&!main.HasExited,"close hides");
            var peer=AutomationElement.FromHandle(Wake());
            Invoke(Find(peer,"主菜单")??throw new Exception("missing menu"));
            AutomationElement? exit=null;
            Wait(()=>{
                var windows=AutomationElement.RootElement.FindAll(TreeScope.Children,new PropertyCondition(AutomationElement.ProcessIdProperty,main.Id));
                foreach(AutomationElement own in windows)
                    if((exit=Find(own,"关闭"))!=null)return true;
                return false;
            },"main menu opened");
            Invoke(exit!);
            Wait(()=>main.HasExited&&main.ExitCode==0,"graceful exit");
            Wait(()=>store.Load().Current!.Current!.Items.Count==0,"profile remains readable");
            return 0;
        }
        catch(Exception ex){Console.WriteLine(ex);return 1;}
        finally{if(!main.HasExited)main.Kill();}
    }
}
