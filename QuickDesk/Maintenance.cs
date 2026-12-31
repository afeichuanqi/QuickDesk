using System.Net.Http;
using Microsoft.Win32;
namespace QuickDesk;
partial class Shell
{
    void ConvertAll(bool relative)
    {
        var next=Store.Decode(Store.Encode(D));
        var preview=next.ConvertPaths(relative);
        if(Ask(preview+"\n确认后会先备份再转换，继续吗？"))Replace(next);
    }
    void Replace(Desk next)
    {
        try
        {
            next.Check();
            store.Backup(D);
            ApplyConfig(next,null);
            EndSearch();Reveal(false);
        }catch(Exception e){Notice("未完成变更。\n"+e.Message);}
    }
    async void Backup()
    {
        try
        {
            var copy=Store.Decode(Store.Encode(D));
            var path=await Task.Run(()=>store.Backup(copy));
            Notice("备份已保存到\n"+path);
        }catch(Exception e){Notice(e.Message);}
    }
    async void Restore()
    {
        var picker=new OpenFileDialog{InitialDirectory=store.Backups,Filter="QuickDesk|*.json"};
        if(Dialog(()=>picker.ShowDialog(this))!=true)return;
        try
        {
            var next=await Task.Run(()=>Store.Decode(File.ReadAllText(picker.FileName)));
            if(Ask($"将恢复 {next.Groups.Count} 个分组、{next.Pages.Count()} 个标签和 {next.Links.Count()} 个条目。当前配置会先备份，继续吗？"))Replace(next);
        }catch(Exception e){Notice("无法恢复。\n"+e.Message);}
    }
    async void RefreshIcons(Tag? page)
    {
        var items=(page==null?D.Links:page.Items).ToArray();
        var icons=await Task.WhenAll(items.Select(l=>Icons.Get(l,true)));
        if(page==null||page==vm.Page)Draw();
        Notice($"已刷新 {icons.Count(i=>i!=null)} 个图标，失败 {icons.Count(i=>i==null)} 个。");
    }
    async void Compact()
    {
        try
        {
            await writes;
            var links=D.Links.ToArray();
            var result=await Task.Run(()=>{store.Compact();return Icons.Trim(links);});
            Notice($"SQLite 整理完成，回收 {result} 个无引用缓存文件。");
        }catch(Exception e){Notice(e.Message);}
    }
    void Help(string file="使用说明.txt")=>OpenResource(Path.Combine(AppContext.BaseDirectory,"Help",file));
    async void OpenResource(string path)
    {
        try{await Task.Run(()=>{using var p=Process.Start(new ProcessStartInfo(path){UseShellExecute=true});});}
        catch(Exception e){Notice(e.Message);}
    }
    static readonly HttpClient http=new(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(6),MaxResponseContentBufferSize=65536};
    async void Online(bool update)
    {
        try
        {
            var config=Path.Combine(AppContext.BaseDirectory,"Help","links.json");
            using var json=JsonDocument.Parse(await File.ReadAllTextAsync(config));
            var value=json.RootElement.GetProperty(update?"updates":"donate").GetString();
            if(!Uri.TryCreate(value,UriKind.Absolute,out var url)||url.Scheme!="https")
            {Notice("未配置"+(update?"可信发布源":"打赏地址")+"。请参阅使用说明，配置程序目录中的 Help\\links.json。");return;}
            if(!update){if(Ask("打开打赏页面？\n"+url))OpenResource(url.AbsoluteUri);return;}
            using var manifest=JsonDocument.Parse(await http.GetStringAsync(url));
            var version=Version.Parse(manifest.RootElement.GetProperty("version").GetString()!);
            var page=new Uri(manifest.RootElement.GetProperty("page").GetString()!);
            if(page.Scheme!="https"||page.Authority!=url.Authority)throw new InvalidDataException("发布页必须与配置的 HTTPS 地址同源。");
            if(version<=Product.Version)Notice("已是最新版本。");
            else if(Ask("发现新版本 "+version+"，打开发布页？\n"+page))OpenResource(page.AbsoluteUri);
        }catch(Exception e){Notice("无法读取发布或打赏配置。\n"+e.Message);}
    }
}
