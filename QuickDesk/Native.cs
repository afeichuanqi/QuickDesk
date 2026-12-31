using System.Windows.Automation;
using System.Windows.Interop;
using System.Text;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
namespace QuickDesk;
sealed class HotKeys(IntPtr window) : IDisposable
{
    [DllImport("user32.dll",SetLastError=true)]static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    readonly Dictionary<(uint,uint),int> registered=[];
    Dictionary<int,Action> callbacks=[];
    int serial;
    public void Invoke(int id){if(callbacks.TryGetValue(id,out var run))run();}
    public static (uint,uint) Parse(string text)
    {
        var parts=text.Split('+',StringSplitOptions.TrimEntries);
        uint mods=0;
        foreach(var p in parts[..^1])
        {
            uint flag=p.ToLowerInvariant() switch{"ctrl"=>2,"shift"=>4,"alt"=>1,"win"=>8,_=>0};
            if(flag==0||(mods&flag)!=0)throw new ArgumentException("无效修饰键："+text);
            mods|=flag;
        }
        var last=parts[^1];
        if(last.Length==1&&char.IsAsciiDigit(last[0]))last="D"+last;
        if(!Enum.TryParse<Key>(last,true,out var key)||!Enum.IsDefined(key)||KeyInterop.VirtualKeyFromKey(key)==0||
            key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System||
            mods==0 && key is not (>=Key.F1 and <=Key.F24))
            throw new ArgumentException("请按组合键，例如 Ctrl + Shift + S，或按退格键清除。");
        return (mods,(uint)KeyInterop.VirtualKeyFromKey(key));
    }
    public void Apply(IEnumerable<(string Key,Action Run)> bindings,bool tolerate=false)
    {
        Dictionary<int,Action> next=[];
        List<(uint,uint)> added=[];
        var errors=new List<string>();
        foreach(var (name,run) in bindings)
        {
            if(name=="")continue;
            try
            {
                var k=Parse(name);
                if(!registered.TryGetValue(k,out int id))
                {
                    do{serial=serial%0xbffe+1;}while(registered.ContainsValue(serial));
                    id=serial;
                    if(!RegisterHotKey(window,id,k.Item1|0x4000,k.Item2))
                        throw new InvalidOperationException($"{name} 注册失败，可能已被占用或由系统保留（{Marshal.GetLastWin32Error()}）。");
                    registered[k]=id;
                    added.Add(k);
                }
                if(!next.TryAdd(id,run))throw new InvalidOperationException("快捷键重复："+name);
            }
            catch(Exception e){errors.Add(e.Message);}
        }
        if(errors.Count>0&&!tolerate)
        {
            foreach(var k in added){UnregisterHotKey(window,registered[k]);registered.Remove(k);}
        }
        else
        {
            foreach(var k in registered.Keys.Where(k=>!next.ContainsKey(registered[k])).ToArray())
            {UnregisterHotKey(window,registered[k]);registered.Remove(k);}
            callbacks=next;
        }
        if(errors.Count>0)throw new InvalidOperationException(string.Join("\n",errors.Distinct()));
    }
    public void Dispose()=>Apply([]);
}

static class Startup
{
    const string PathKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static string Command=>"\""+Environment.ProcessPath+"\""+(Environment.GetCommandLineArgs() is [_, "--data",_]?" --data \""+Path.TrimEndingDirectorySeparator(Product.Root)+"\"":"");
    public static bool Enabled
    {
        get
        {
            using var key=Registry.CurrentUser.OpenSubKey(PathKey);
            return string.Equals(key?.GetValue(Product.Name) as string,Command,StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key=Registry.CurrentUser.CreateSubKey(PathKey);
            if(value)key.SetValue(Product.Name,Command);
            else if(Enabled)key.DeleteValue(Product.Name,false);
        }
    }
}

sealed class MouseTriggers(Action toggle) : IDisposable
{
    delegate IntPtr Hook(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetWindowsHookEx(int type,Hook proc,IntPtr module,uint thread);
    [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr msg,IntPtr data);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Drawing.Point pt);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr h,int flag);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder buffer,int max);
    [DllImport("kernel32.dll")]static extern IntPtr GetModuleHandle(string? name);
    IntPtr handle;
    Hook? callback;
    Options opts=new();
    Drawing.Point previous;
    long time;
    public void Apply(Options s)
    {
        if(!s.Middle&&!s.Desktop&&!s.Taskbar)Dispose();
        else if(handle==IntPtr.Zero)
        {
            callback=OnMouse;
            handle=SetWindowsHookEx(14,callback,GetModuleHandle(null),0);
            if(handle==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
        }
        time=0;
        opts=s;
    }
    static bool Blank(Drawing.Point p,bool desktop,bool bar)
    {
        var root=GetAncestor(WindowFromPoint(p),2);
        var cls=new StringBuilder(128);
        GetClassName(root,cls,128);
        bool desk=desktop&&cls.ToString() is "Progman" or "WorkerW";
        bool task=bar&&cls.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
        if(!desk&&!task)return false;
        var item=AutomationElement.FromPoint(new Point(p.X,p.Y)).Current;
        if(desk)return item.ControlType==ControlType.List&&item.ClassName=="SysListView32";
        return item.ControlType!=ControlType.Button && item.ControlType!=ControlType.ListItem &&
            item.ClassName is "MSTaskListWClass" or "MSTaskSwWClass" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Taskbar.TaskbarFrame";
    }
    IntPtr OnMouse(int code,IntPtr msg,IntPtr data)
    {
        if(code>=0&&msg==0x207&&opts.Middle)Application.Current.Dispatcher.InvokeAsync(toggle);
        if(code>=0&&msg==0x201&&(opts.Desktop||opts.Taskbar))
        {
            var p=Marshal.PtrToStructure<Drawing.Point>(data);
            var now=Environment.TickCount64;
            var size=Forms.SystemInformation.DoubleClickSize;
            if(time>0&&now-time<=Forms.SystemInformation.DoubleClickTime&&Math.Abs(previous.X-p.X)<=size.Width/2&&Math.Abs(previous.Y-p.Y)<=size.Height/2)
            {
                time=0;
                var config=opts;
                Task.Run(()=>
                {
                    try{if(Blank(p,config.Desktop,config.Taskbar))Application.Current.Dispatcher.InvokeAsync(()=>{if(handle!=0&&config==opts)toggle();});}catch{}
                });
            }
            else{previous=p;time=now;}
        }
        return CallNextHookEx(handle,code,msg,data);
    }
    public void Dispose(){if(handle!=0)UnhookWindowsHookEx(handle);handle=IntPtr.Zero;callback=null;}
}

[Flags]
enum DockSide { None=0, Left=1, Right=2, Top=4, Bottom=8 }

static class ScreenHost
{
    const int WindowStyleIndex=-16;
    const int MaximizeBox=0x00010000;
    const uint RefreshFrame=0x0037;
    [StructLayout(LayoutKind.Sequential)]struct Bounds{public int L,T,R,B;}
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr w,out Bounds r);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetWindowStyle(IntPtr hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")]static extern int SetWindowStyle(IntPtr hwnd,int index,int style);
    [DllImport("user32.dll")]public static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll",EntryPoint="GetCursorPos")]public static extern bool TryGetCursorPosition(out Drawing.Point cursor);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    public static bool PrimaryButtonDown=>GetAsyncKeyState(Forms.SystemInformation.MouseButtonsSwapped?0x02:0x01)<0;
    public static void DisableMaximize(IntPtr hwnd)
    {
        int style=GetWindowStyle(hwnd,WindowStyleIndex);
        if((style&MaximizeBox)==0)return;
        SetWindowStyle(hwnd,WindowStyleIndex,style&~MaximizeBox);
        SetWindowPos(hwnd,IntPtr.Zero,0,0,0,0,RefreshFrame);
    }
    public static Drawing.Rectangle Rect(IntPtr h)
    {
        GetWindowRect(h,out var b);
        return Drawing.Rectangle.FromLTRB(b.L,b.T,b.R,b.B);
    }
    public static bool Full(IntPtr self,Forms.Screen screen)
    {
        var h=GetForegroundWindow();
        if(h==IntPtr.Zero||h==self||h==GetShellWindow())return false;
        var b=Rect(h);
        return b.Contains(screen.Bounds);
    }
    public static void Fit(IntPtr h,int? x=null,int? y=null)
    {
        var current=Rect(h);
        var requested=new Drawing.Rectangle(x??current.X,y??current.Y,current.Width,current.Height);
        var fitted=FitBounds(requested,Forms.Screen.FromRectangle(requested).WorkingArea);
        if(fitted!=current)
            SetWindowPos(h,IntPtr.Zero,fitted.X,fitted.Y,fitted.Width,fitted.Height,0x14);
    }
    static Drawing.Rectangle FitBounds(Drawing.Rectangle rect,Drawing.Rectangle area)
    {
        int width=Math.Min(area.Width,rect.Width),height=Math.Min(area.Height,rect.Height);
        int x=Math.Clamp(rect.X,area.Left,area.Right-width),y=Math.Clamp(rect.Y,area.Top,area.Bottom-height);
        return new Drawing.Rectangle(x,y,width,height);
    }
    public static bool KeepDragVisible(IntPtr bounds)
    {
        var b=Marshal.PtrToStructure<Bounds>(bounds);
        var rect=Drawing.Rectangle.FromLTRB(b.L,b.T,b.R,b.B);
        var screen=Forms.Screen.FromRectangle(rect);
        if(screen.Bounds.IntersectsWith(rect))return false;
        var fitted=FitBounds(rect,screen.WorkingArea);
        // Move the drag rectangle without changing its size mid-drag.
        b.L=fitted.Left;b.T=fitted.Top;b.R=b.L+rect.Width;b.B=b.T+rect.Height;
        Marshal.StructureToPtr(b,bounds,false);
        return true;
    }
    public static DockSide EdgeOf(Drawing.Rectangle r,Drawing.Rectangle a,bool corners,int distance=5)
    {
        var horizontal=DockSide.None;
        var vertical=DockSide.None;
        if(Math.Abs(r.Left-a.Left)<=distance)horizontal|=DockSide.Left;
        if(Math.Abs(r.Right-a.Right)<=distance)horizontal|=DockSide.Right;
        if(Math.Abs(r.Top-a.Top)<=distance)vertical|=DockSide.Top;
        if(Math.Abs(r.Bottom-a.Bottom)<=distance)vertical|=DockSide.Bottom;
        if(!corners&&horizontal!=DockSide.None&&vertical!=DockSide.None)return DockSide.None;
        return horizontal|vertical;
    }
    public static void SnapToEdge(IntPtr hwnd,bool corners,int distance)
    {
        var rect=Rect(hwnd);
        var area=Forms.Screen.FromRectangle(rect).WorkingArea;
        var sides=EdgeOf(rect,area,corners,distance);
        if(sides==DockSide.None)return;
        FitToEdge(hwnd,rect,area,sides);
    }
    public static Drawing.Rectangle FitToEdge(IntPtr hwnd,Drawing.Rectangle rect,Drawing.Rectangle area,DockSide sides)
    {
        var fitted=FitBounds(rect,area);
        if(sides.HasFlag(DockSide.Left))fitted.X=area.Left;
        else if(sides.HasFlag(DockSide.Right))fitted.X=area.Right-fitted.Width;
        if(sides.HasFlag(DockSide.Top))fitted.Y=area.Top;
        else if(sides.HasFlag(DockSide.Bottom))fitted.Y=area.Bottom-fitted.Height;
        if(fitted!=rect && SetWindowPos(hwnd,IntPtr.Zero,fitted.X,fitted.Y,fitted.Width,fitted.Height,0x14))
            return Rect(hwnd);
        return rect;
    }
    public static DockSide DockedEdgeAt(Drawing.Point cursor,Drawing.Rectangle docked,Drawing.Rectangle area,
        Drawing.Rectangle bounds,DockSide sides,int distance)
    {
        if(sides==DockSide.None||!bounds.Contains(cursor))return DockSide.None;
        bool Near(int position,int workEdge,int screenEdge)
            =>Math.Abs(position-workEdge)<=distance||Math.Abs(position-screenEdge)<=distance;

        if(cursor.Y>=docked.Top&&cursor.Y<docked.Bottom)
        {
            if(sides.HasFlag(DockSide.Left)&&Near(cursor.X,area.Left,bounds.Left))return DockSide.Left;
            if(sides.HasFlag(DockSide.Right)&&Near(cursor.X,area.Right-1,bounds.Right-1))return DockSide.Right;
        }
        if(cursor.X>=docked.Left&&cursor.X<docked.Right)
        {
            if(sides.HasFlag(DockSide.Top)&&Near(cursor.Y,area.Top,bounds.Top))return DockSide.Top;
            if(sides.HasFlag(DockSide.Bottom)&&Near(cursor.Y,area.Bottom-1,bounds.Bottom-1))return DockSide.Bottom;
        }
        return DockSide.None;
    }
}
