using ComData=System.Runtime.InteropServices.ComTypes.IDataObject;

namespace QuickDesk;

static class ShellDrop
{
    const string IdList="Shell IDList Array";
    const string AppsFolder="::{4234D49B-0245-4DF3-B780-3893943456E1}";
    const uint AbsoluteParsing=0x80028000,FileSystemPath=0x80058000;

    [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr context,in Guid handler,in Guid iid,out IntPtr result);
        void GetParent(out IShellItem parent);
        [return:MarshalAs(UnmanagedType.LPWStr)]string GetDisplayName(uint format);
    }

    [DllImport("shell32.dll",PreserveSig=false)]
    static extern void SHGetItemFromDataObject(ComData data,uint flags,in Guid iid,out IShellItem item);
    [DllImport("shell32.dll")]
    static extern int SHGetNameFromIDList(byte[] pidl,uint format,[MarshalAs(UnmanagedType.LPWStr)]out string name);

    public static DragDropEffects Effect(IDataObject data,DragDropEffects allowed)
    {
        if(!data.GetDataPresent(DataFormats.FileDrop)&&!data.GetDataPresent(IdList,false)&&
            !data.GetDataPresent(DataFormats.UnicodeText))return DragDropEffects.None;
        // Start can offer only a link. Never tell Explorer to move the source.
        return (allowed&DragDropEffects.Copy)!=0?DragDropEffects.Copy:allowed&DragDropEffects.Link;
    }

    public static string[] Read(IDataObject data)
    {
        if(data.GetDataPresent(DataFormats.FileDrop)&&data.GetData(DataFormats.FileDrop) is string[] {Length:>0} files)
            return files;
        if(data.GetDataPresent(IdList,false)&&data is ComData native)
        {
            // Read the shell item while the original OLE data object is still valid.
            const uint onlyIfOne=8;
            SHGetItemFromDataObject(native,onlyIfOne,typeof(IShellItem).GUID,out var item);
            try
            {
                item.GetParent(out var parent);
                try
                {
                    if(parent.GetDisplayName(AbsoluteParsing).Equals(AppsFolder,StringComparison.OrdinalIgnoreCase))
                        return [Product.AppPrefix+item.GetDisplayName(AbsoluteParsing)];
                }
                finally{Marshal.ReleaseComObject(parent);}
            }
            finally{Marshal.ReleaseComObject(item);}
        }
        if(data.GetData(DataFormats.UnicodeText) is string text&&Product.Web(text.Trim()))return [text.Trim()];
        return [];
    }

    // Resolve the registered Start shortcut so desktop apps keep their arguments and working directory.
    public static (string Name,string Target) ResolveApp(string path)
    {
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true)!)!;
        dynamic? apps=null,app=null;
        try
        {
            apps=shell.NameSpace("shell:AppsFolder");
            app=apps.ParseName(path[Product.AppPrefix.Length..])??throw new IOException("找不到开始菜单应用");
            string name=app.Name;
            if(Product.WindowsApp(path))return (name,path);
            if(app.ExtendedProperty("System.AppUserModel.BestShortcut") is byte[] {Length:>0} pidl&&
                SHGetNameFromIDList(pidl,FileSystemPath,out var shortcut)>=0&&File.Exists(shortcut))
                return (name,shortcut);
            if(app.ExtendedProperty("System.Link.TargetParsingPath") is string file&&Path.IsPathFullyQualified(file))
                return (name,file);
            throw new IOException("无法定位开始菜单快捷方式");
        }
        finally
        {
            if(app!=null)Marshal.ReleaseComObject((object)app);
            if(apps!=null)Marshal.ReleaseComObject((object)apps);
            Marshal.ReleaseComObject((object)shell);
        }
    }
}
