using System.Collections.Concurrent;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using TinyPinyin;
using System.Text;
using System.Security.Cryptography;

namespace QuickDesk;
static class Finder
{
    static readonly ConcurrentDictionary<string,string[]> Words=new();
    static string[] Forms(string s)=>Words.GetOrAdd(s,n=>n.Any(PinyinHelper.IsChinese)?
        [n,PinyinHelper.GetPinyin(n,""),PinyinHelper.GetPinyinInitials(n)]:[n]);
    public static Hit[] Local(Hit[] items,string q,int limit,CancellationToken cancel)
    {
        int Rank(Hit h)
        {
            cancel.ThrowIfCancellationRequested();
            int rank=3;
            foreach(var name in new[]{h.Item.Name,h.Item.Target,h.Group!.Name,h.Tag!.Name})
            foreach(var value in Forms(name))
            {
                int i=value.IndexOf(q,StringComparison.OrdinalIgnoreCase);
                if(i==0&&q.Length==value.Length)return 0;
                if(i>=0)rank=Math.Min(rank,i==0?1:2);
            }
            return rank;
        }
        return items.Select(h=>(h,r:Rank(h))).Where(p=>p.r<3).OrderBy(p=>p.r).ThenByDescending(p=>p.h.Item.Count)
            .Take(limit==0?int.MaxValue:limit).Select(p=>p.h).ToArray();
    }
    public static Hit[] MergeExternal(IEnumerable<string> paths,Hit[] all)
    {
        var seen=new HashSet<string>(all.Where(x=>x.Item.Kind==Kind.Local).Select(x=>x.Item.Actual()),StringComparer.OrdinalIgnoreCase);
        return paths.Where(Path.IsPathFullyQualified).Select(Path.GetFullPath).Where(seen.Add).Take(16).Select(p=>new Hit(null,null,Link.Local(p))).ToArray();
    }
    public static async Task<Hit[]> External(string q,Hit[] all,CancellationToken cancel)
    {
        string exe=Path.Combine(AppContext.BaseDirectory,"es.exe");
        if(!File.Exists(exe))throw new IOException("未找到 Everything 命令行组件 es.exe，请查看帮助。");
        var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
        foreach(string v in new[]{"-n","16","-no-folder-append-path-separator","-search",q})info.ArgumentList.Add(v);
        using var p=Process.Start(info)??throw new IOException("无法启动 Everything 命令行组件。");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(3500);
        try
        {
            var output=p.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors=p.StandardError.ReadToEndAsync(timeout.Token);
            await p.WaitForExitAsync(timeout.Token);
            if(p.ExitCode!=0)throw new IOException($"Everything 查询失败 ({p.ExitCode})，请确认已启动并启用 IPC。"+await errors);
            return MergeExternal((await output).Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries),all);
        }
        catch(OperationCanceledException)
        {
            if(!p.HasExited)p.Kill();
            cancel.ThrowIfCancellationRequested();
            throw new TimeoutException("Everything 查询超时。");
        }
    }
}

static class Icons
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Info
    {
        public IntPtr Icon;
        public int Index;
        public uint Attr;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)] public string Type;
    }
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string file,uint attr,out Info info,uint size,uint flags);
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
    static readonly SemaphoreSlim slots=new(5);
    static readonly ConcurrentDictionary<string,ImageSource> cache=new();
    static string Folder=>Path.Combine(Product.Root,"Cache");
    static string Key(Link l)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{l.Kind}|{l.Target}|{l.Icon}")));
    public static int Trim(IEnumerable<Link> items)
    {
        var keep=items.Select(Key).ToHashSet();
        int count=0;
        if(Directory.Exists(Folder))
            foreach(string f in Directory.EnumerateFiles(Folder,"*.png"))
            {
                var k=Path.GetFileNameWithoutExtension(f);
                if(k.Length!=64||!k.All(Uri.IsHexDigit)||keep.Contains(k))continue;
                cache.TryRemove(k,out _);
                File.Delete(f);
                count++;
            }
        return count;
    }
    static BitmapSource ReadBitmap(string path)
    {
        using var stream=File.OpenRead(path);
        var image=new BitmapImage();
        image.BeginInit();
        image.StreamSource=stream;
        image.CacheOption=BitmapCacheOption.OnLoad;
        image.DecodePixelWidth=128;
        image.EndInit();
        image.Freeze();
        return image;
    }
    static BitmapSource? ReadShellIcon(string path,bool byFileType=false)
    {
        const uint iconFlag=0x100, useFileAttributes=0x10, normalFile=0x80;
        uint flags=iconFlag|(byFileType?useFileAttributes:0);
        var result=SHGetFileInfo(path,normalFile,out var i,(uint)Marshal.SizeOf<Info>(),flags);
        if(i.Icon==IntPtr.Zero)return null;
        try
        {
            if(result==IntPtr.Zero)return null;
            var b=Imaging.CreateBitmapSourceFromHIcon(i.Icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            b.Freeze();
            return b;
        }
        finally{DestroyIcon(i.Icon);}
    }
    static BitmapSource? ReadCustomIcon(string icon)
    {
        try
        {
            var path=Product.Resolve(icon);
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".png" or ".ico" or ".bmp" or ".jpeg" or ".jpg"=>File.Exists(path)?ReadBitmap(path):null,
                _=>ReadShellIcon(path)
            };
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or FormatException or COMException)
        {
            return null;
        }
    }
    static BitmapSource? ReadTargetIcon(Link l)
    {
        if(l.Kind==Kind.Url)return ReadShellIcon("web.url",byFileType:true);
        var path=l.Kind switch
        {
            Kind.System when l.Target=="settings"=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"ImmersiveControlPanel","SystemSettings.exe"),
            Kind.System=>Product.Actions[l.Target].File,
            _=>l.Actual()
        };
        return ReadShellIcon(path);
    }
    public static async Task<ImageSource?> Get(Link item,bool refresh=false,CancellationToken stop=default)
    {
        var key=Key(item);
        if(!refresh&&cache.TryGetValue(key,out var saved))return saved;
        await slots.WaitAsync(stop);
        try
        {
            if(!refresh&&cache.TryGetValue(key,out saved))return saved;
            return await Task.Run(()=>
            {
                var path=Path.Combine(Folder,key+".png");
                if(refresh)cache.TryRemove(key,out _);
                if(!refresh&&File.Exists(path))
                    try{return cache[key]=ReadBitmap(path);}catch{}
                var customIcon=item.Icon;
                var bmp=customIcon==""?ReadTargetIcon(item):ReadCustomIcon(customIcon);
                // A temporary fallback should not replace the requested custom icon in the cache.
                if(bmp==null)return customIcon==""?null:ReadTargetIcon(item);
                try
                {
                    Directory.CreateDirectory(Folder);
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bmp));
                    using var stream=File.Create(path);
                    png.Save(stream);
                }
                catch(IOException){}
                return cache[key]=bmp;
            },stop);
        }
        catch(Exception){return null;}
        finally{slots.Release();}
    }
}

record ImportResult(List<Link> Added,List<string> Duplicates,List<string> Failed)
{
    public static ImportResult Scan(string[] paths,Link[] existing)
    {
        var result=new ImportResult([],[],[]);
        var seen=existing.Select(l=>l.Actual()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var path in paths)
        {
            try
            {
                Link l;
                if(Product.Web(path))l=new(){Name=new Uri(path).Host,Target=path,Kind=Kind.Url};
                else
                {
                    var file=Product.Resolve(path);
                    if(!File.Exists(file)&&!Directory.Exists(file))throw new IOException("目标不可访问");
                    l=Link.Local(file);
                }
                if(!seen.Add(l.Actual()))result.Duplicates.Add(path);
                else result.Added.Add(l);
            }
            catch(Exception e){result.Failed.Add(path+" · "+e.Message);}
        }
        return result;
    }
}

