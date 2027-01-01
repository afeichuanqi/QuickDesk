global using System;
global using System.IO;
global using System.Linq;
global using System.Collections.Generic;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Diagnostics;
global using System.Text.Json;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Input;
global using System.Windows.Media;
global using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using System.ComponentModel;

namespace QuickDesk;

static class Product
{
    public const string Name = "QuickDesk";
    public static readonly Version Version = typeof(Product).Assembly.GetName().Version!;
    public static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);
    public static string Resolve(string path) => Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')), Root);
    public static bool Web(string s) => Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "https" or "http" && u.Host.Length > 0;
    public const string AppPrefix=@"shell:AppsFolder\";
    public static bool WindowsApp(string target)
    {
        if(!target.StartsWith(AppPrefix,StringComparison.OrdinalIgnoreCase))return false;
        var parts=target[AppPrefix.Length..].Split('!');
        return parts.Length==2&&parts.All(p=>p.Length>0&&p.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '.' or '-'));
    }
    public static readonly Dictionary<string,(string Name,string File,string Args)> Actions = new()
    {
        ["settings"]=("系统设置","ms-settings:",""),
        ["control"]=("控制面板",SystemPath("control.exe"),""),
        ["task"]=("任务管理器",SystemPath("Taskmgr.exe"),""),
        ["calc"]=("计算器",SystemPath("calc.exe"),""),
        ["trash"]=("回收站",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"shell:RecycleBinFolder")
    };
    public static string SystemPath(string name) => Path.Combine(Environment.SystemDirectory,name);
}

class Options
{
    public bool Hidden {get;set;}
    public bool NoTray {get;set;}
    public bool Edge {get;set;}=true;
    public bool Corners {get;set;}
    public bool Pin {get;set;}=true;
    public bool Dnd {get;set;}=true;
    public bool Confirm {get;set;}=true;
    public bool Count {get;set;}=true;
    public string ToggleKey {get;set;}="Ctrl + Shift + S";
    public string SearchKey {get;set;}="Ctrl + Alt + F";
    public int Limit {get;set;}
    public bool Everything {get;set;}
    public bool Middle {get;set;}
    public bool Desktop {get;set;}
    public bool Taskbar {get;set;}
    public bool Follow {get;set;}
    public bool Blur {get;set;}
    public bool After {get;set;}
    public bool Double {get;set;}
    public bool HoverGroup {get;set;}
    public bool HoverTag {get;set;}
    public int GroupDelay {get;set;}
    public int TagDelay {get;set;}
    public string Theme {get;set;}="system";
    public int GroupWidth {get;set;}=72;
    public bool AutoGroup {get;set;}
    public int TagWidth {get;set;}=72;
    public bool AutoTag {get;set;}
    public TextAlignment Align {get;set;}=TextAlignment.Center;
    public bool Date {get;set;}=true;
    public bool Lens {get;set;}=true;
    public bool Menu {get;set;}=true;
    public bool Single {get;set;}=true;
    public bool Tips {get;set;}=true;
    public bool TitleBar {get;set;}=true;
    public bool GroupsBar {get;set;}=true;
    public bool TagsBar {get;set;}=true;
    public int Size {get;set;}=32;
    public bool List {get;set;}
    public double Width {get;set;}=419;
    public double Height {get;set;}=570;
    public int? X {get;set;}
    public int? Y {get;set;}
    public Options Copy() => (Options)MemberwiseClone();
}

abstract class Entity
{
    public Guid Id {get;init;}=Guid.NewGuid();
    public string Name {get;set;}="";
    public override string ToString()=>Name;
}
class Group : Entity
{
    public List<Tag> Tags {get;init;}=[];
    public Guid? Active {get;set;}
    [JsonIgnore] public Tag? Current => Tags.Find(t=>t.Id==Active);
}
class Tag : Entity
{
    public int Size {get;set;}=32;
    public bool List {get;set;}
    public List<Link> Items {get;init;}=[];
}
enum Kind { Local, Url, System, WindowsApp }
class Link : Entity
{
    public Kind Kind {get;set;}
    public string Target {get;set;}="";
    public string Args {get;set;}="";
    public string Work {get;set;}="";
    public string Icon {get;set;}="";
    public string Key {get;set;}="";
    public string Remark {get;set;}="";
    public long Count {get;set;}
    public Link Copy() => (Link)MemberwiseClone();
    public string Actual() => Kind==Kind.Local ? Product.Resolve(Target) : Target;
    public static Link Local(string path) => new(){Name=Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is {Length:>0} n?n:path,Target=path};

    public ProcessStartInfo Command(bool admin=false)
    {
        var cmd=new ProcessStartInfo {UseShellExecute=true};
        if(Kind==Kind.System)
        {
            var action=Product.Actions[Target];
            cmd.FileName=action.File;
            cmd.Arguments=action.Args;
        }
        else if(Kind==Kind.Url)
        {
            if(!Product.Web(Target)) throw new ArgumentException("请输入 HTTP 或 HTTPS 网址");
            cmd.FileName=Target;
        }
        else if(Kind==Kind.WindowsApp)
        {
            if(!Product.WindowsApp(Target))throw new ArgumentException("Windows 应用路径无效");
            cmd.FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            cmd.ArgumentList.Add(Target);
        }
        else
        {
            string file=Actual();
            if(!File.Exists(file)&&!Directory.Exists(file)) throw new FileNotFoundException("找不到目标，请检查路径或重新定位。\n"+file);
            cmd.FileName=file;
            if(!file.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))
            {
                cmd.Arguments=Args;
                cmd.WorkingDirectory=Work==""?Path.GetDirectoryName(file)??"":Product.Resolve(Work);
                if(cmd.WorkingDirectory!=""&&!Directory.Exists(cmd.WorkingDirectory)) throw new DirectoryNotFoundException("起始目录不存在，请编辑起始目录。");
            }
            if(admin) cmd.Verb="runas";
        }
        return cmd;
    }
}

record Hit(Group? Group, Tag? Tag, Link Item)
{
    public Visibility Divider {get;init;}=Visibility.Collapsed;
    public string Location => Group==null?"Everything · "+Item.Target:Group.Name+" / "+Tag!.Name;
}
class Desk
{
    public int Schema {get;init;}=1;
    public Options Settings {get;set;}=new();
    public List<Group> Groups {get;init;}=[];
    public Guid? Active {get;set;}
    [JsonIgnore] public Group? Current => Groups.Find(g=>g.Id==Active);
    [JsonIgnore] public IEnumerable<Tag> Pages => Groups.SelectMany(g=>g.Tags);
    [JsonIgnore] public IEnumerable<Link> Links => Pages.SelectMany(t=>t.Items);
    public IEnumerable<Hit> All() => from g in Groups from t in g.Tags from l in t.Items select new Hit(g,t,l);
    public static readonly int[] Sizes=[16,24,32,48,64];
    public Group NewGroup(string name)
    {
        var g=new Group{Name=name};
        Groups.Add(g);
        Active=g.Id;
        return g;
    }
    public Tag NewTag(Group g,string name)
    {
        var t=new Tag{Name=name,Size=Settings.Size,List=Settings.List};
        g.Tags.Add(t);
        g.Active=t.Id;
        return t;
    }
    public static Desk Fresh()
    {
        var d=new Desk();
        d.NewTag(d.NewGroup("常用工具"),"常用");
        return d;
    }
    public void Normalize()
    {
        if(Current==null) Active=Groups.FirstOrDefault()?.Id;
        foreach(var g in Groups) if(g.Current==null) g.Active=g.Tags.FirstOrDefault()?.Id;
    }
    public static void Move<T>(List<T> from,List<T> to,T item,int index)
    {
        if(!from.Remove(item))return;
        to.Insert(Math.Clamp(index,0,to.Count),item);
    }
    public void Style(Tag? page,int? size,bool? list)
    {
        if(page==null){ Settings.Size=size??Settings.Size; Settings.List=list??Settings.List; }
        foreach(var t in page==null?Pages:new[]{page}) {t.Size=size??t.Size;t.List=list??t.List;}
    }
    public void Check()
    {
        var s=Settings;
        if(Schema!=1 || Groups.Count>0 && Current==null || Groups.Count==0 && Active!=null ||
            Groups.Any(g=>g.Tags.Count>0?g.Current==null:g.Active!=null)) throw new InvalidDataException("版本或选中项引用无效。");
        var ids=new HashSet<Guid>();
        foreach(var e in Groups.Cast<Entity>().Concat(Pages).Concat(Links))
            if(e.Id==Guid.Empty || !ids.Add(e.Id) || string.IsNullOrWhiteSpace(e.Name)) throw new InvalidDataException("名称或标识无效。");
        if(!Sizes.Contains(s.Size)||Pages.Any(t=>!Sizes.Contains(t.Size))||s.GroupWidth is <36 or >500 ||s.TagWidth is <36 or >500 ||
           s.Width is <250 or >20000 || s.Height is <160 or >20000 || s.Limit<0||s.GroupDelay<0||s.TagDelay<0||
           s.ToggleKey==null||s.SearchKey==null||s.Align is not (TextAlignment.Left or TextAlignment.Center or TextAlignment.Right))
            throw new InvalidDataException("布局或操作设置无效。");
        // Older releases wrote dark.xml even when the user never chose a theme.
        s.Theme=s.Theme switch
        {
            "light.xml" or "light"=>"light",
            "dark"=>"dark",
            _=>"system"
        };
        foreach(var l in Links)
        {
            if(!Enum.IsDefined(l.Kind)||string.IsNullOrWhiteSpace(l.Target)||l.Key==null||l.Icon==null||l.Work==null||l.Args==null||l.Remark==null||
              l.Kind==Kind.System&&!Product.Actions.ContainsKey(l.Target)||l.Kind==Kind.Url&&!Product.Web(l.Target)||
              l.Kind==Kind.WindowsApp&&!Product.WindowsApp(l.Target))
                throw new InvalidDataException("快捷方式无效："+l.Name);
            if(l.Kind==Kind.Local){_=l.Actual();if(l.Work!="")_=Product.Resolve(l.Work);}
            if(l.Icon!="")_=Product.Resolve(l.Icon);
        }
    }
    public string ConvertPaths(bool relative)
    {
        int changed=0;
        Dictionary<string,int> skipped=[];
        string Skip(string reason,string path){skipped[reason]=skipped.GetValueOrDefault(reason)+1;return path;}
        string Convert(string path)
        {
            if(path=="")return path;
            if(path.Contains('%'))return Skip("环境变量",path);
            string full=Product.Resolve(path);
            string next=relative?Path.GetRelativePath(Product.Root,full):full;
            if(relative&&Path.IsPathRooted(next))return Skip("跨盘或不同根目录",path);
            if(!StringComparer.OrdinalIgnoreCase.Equals(Product.Resolve(next),full))return Skip("解析不一致",path);
            if(next==path)return Skip("格式相同",path);
            changed++;
            return next;
        }
        foreach(var l in Links)
        {
            if(l.Kind==Kind.Local){l.Target=Convert(l.Target);l.Work=Convert(l.Work);}
            else Skip("网址或系统动作",l.Target);
            l.Icon=Convert(l.Icon);
        }
        return $"将转换 {changed} 个路径。基准目录为 {Product.Root}\n"+string.Join("\n",skipped.Select(k=>$"跳过 {k.Key} {k.Value} 项"));
    }
}

class DeskViewModel(Desk data) : INotifyPropertyChanged
{
    public Desk Data {get;private set;}=data;
    public Group? Group=>Data.Current;
    public Tag? Page=>Group?.Current;
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Change(Desk value){Data=value;Data.Normalize();PropertyChanged?.Invoke(this,new(null));}
    public void Navigate(Group group,Tag? page=null)
    {
        bool groupChanged=Data.Active!=group.Id;
        if(!groupChanged&&(page==null||group.Active==page.Id))return;
        Data.Active=group.Id;
        if(page!=null)group.Active=page.Id;
        if(groupChanged)PropertyChanged?.Invoke(this,new(nameof(Group)));
        PropertyChanged?.Invoke(this,new(nameof(Page)));
    }
}

sealed class Store
{
    public string FileName=>Path.Combine(Product.Root,"desk.db");
    public string Backups=>Path.Combine(Product.Root,"Backups");
    public static string Encode(Desk d){d.Check();return JsonSerializer.Serialize(d);}
    public static Desk Decode(string json)
    {
        using var doc=JsonDocument.Parse(json);
        foreach(var name in new[]{"Schema","Groups","Settings","Active"})_=doc.RootElement.GetProperty(name);
        foreach(var group in doc.RootElement.GetProperty("Groups").EnumerateArray())
        {
            _=group.GetProperty("Id");
            _=group.GetProperty("Active");
            foreach(var tag in group.GetProperty("Tags").EnumerateArray())
            {
                _=tag.GetProperty("Id");
                foreach(var item in tag.GetProperty("Items").EnumerateArray())_=item.GetProperty("Id");
            }
        }
        var d=JsonSerializer.Deserialize<Desk>(json)!;
        d.Check();
        return d;
    }
    public string Backup(Desk d)
    {
        Directory.CreateDirectory(Backups);
        string path=Path.Combine(Backups,$"QuickDesk-{DateTime.Now:yyyyMMdd-HHmmss-fffffff}.json");
        File.WriteAllText(path,Encode(d));
        return path;
    }
    SqliteConnection Open()
    {
        var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=FileName,Pooling=false}.ToString());
        c.Open();
        return c;
    }
    public Desk Load()
    {
        Directory.CreateDirectory(Product.Root);
        if(!File.Exists(FileName)){var first=Desk.Fresh();Save(first);return first;}
        using var c=Open();
        using var cmd=c.CreateCommand();
        cmd.CommandText="PRAGMA quick_check";
        if(cmd.ExecuteScalar()?.ToString()!="ok")throw new InvalidDataException("数据库完整性检查失败");
        cmd.CommandText="SELECT document FROM state WHERE id=1";
        return Decode(cmd.ExecuteScalar() as string??throw new InvalidDataException("缺少数据记录"));
    }
    public void Save(Desk d)=>Write(Encode(d));
    public void Write(string json)
    {
        using var c=Open();
        using var tx=c.BeginTransaction();
        using var cmd=c.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="CREATE TABLE IF NOT EXISTS state(id INTEGER PRIMARY KEY CHECK(id=1), document TEXT NOT NULL); INSERT OR REPLACE INTO state VALUES(1,$json)";
        cmd.Parameters.AddWithValue("$json",json);
        cmd.ExecuteNonQuery();
        tx.Commit();
    }
    public void Compact()
    {
        using var c=Open();
        using var cmd=c.CreateCommand();
        cmd.CommandText="VACUUM";
        cmd.ExecuteNonQuery();
    }
}
