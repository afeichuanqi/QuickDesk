namespace QuickDesk;

partial class Shell
{
    readonly CancellationTokenSource updateStop=new();
    Task<Release>? checking;
    bool updating;

    internal void ShowRelease(Release release)
    {
        bool newer=release.Version>Product.Version;
        updateDot.Visibility=V(newer);
        menu.ToolTip=newer?$"主菜单 · 发现新版本 {release.Tag}":"主菜单";
    }
    async Task<Release> CheckRelease()
    {
        if(checking!=null)return await checking;
        try
        {
            checking=Updates.Latest(updateStop.Token);
            var release=await checking;
            ShowRelease(release);
            return release;
        }
        finally{checking=null;}
    }
    internal async void WatchUpdates()
    {
        using var timer=new PeriodicTimer(TimeSpan.FromHours(6));
        try
        {
            do
            {
                try{await CheckRelease();}
                catch(Exception ex){Debug.WriteLine(ex.Message);}
            }while(await timer.WaitForNextTickAsync(updateStop.Token));
        }
        catch(OperationCanceledException) when(quitting){}
    }

    void UpdateApp()
    {
        if(updating||quitting)return;
        updating=true;
        string? message=null;
        var status=Label("正在检查新版本…");
        var bar=new ProgressBar{Height=6,Margin=new(0,12,0,14),IsIndeterminate=true};
        var window=new Window{
            Title="QuickDesk 更新",Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=340,SizeToContent=SizeToContent.Height,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,
            Topmost=Topmost,FontFamily=FontFamily,FontSize=FontSize
        };
        window.SetResourceReference(BackgroundProperty,"Body");
        window.SetResourceReference(ForegroundProperty,"Ink");
        var cancel=Btn("取消",window.Close);
        cancel.IsCancel=true;cancel.HorizontalAlignment=HorizontalAlignment.Right;
        window.Content=new StackPanel{Margin=new(18),Children={status,bar,cancel}};
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(updateStop.Token);
        window.Closed+=(_,_)=>stop.Cancel();
        window.ContentRendered+=async (_,_)=>{
            Release? release=null;
            string? stage=null;
            try
            {
                release=await CheckRelease().WaitAsync(stop.Token);
                if(release.Version<=Product.Version)
                {
                    message=release.Version==Product.Version
                        ?$"当前已是最新版本（{release.Tag}）。"
                        :$"当前版本 v{Product.Version.ToString(3)}，高于 GitHub 返回的版本 {release.Tag}。";
                    return;
                }
                if(!Updates.CanInstall){OpenPage(release.Page);return;}
                status.Text=$"发现新版本 {release.Tag}";
                if(!Ask($"当前版本 v{Product.Version.ToString(3)}，发现新版本 {release.Tag}。\n现在下载并自动重启 QuickDesk 吗？"))return;
                status.Text=$"正在下载 {release.Tag}…";
                var progress=new Progress<int>(n=>{bar.IsIndeterminate=false;bar.Value=n;});
                stage=Environment.ProcessPath+"."+Guid.NewGuid().ToString("N")+".tmp";
                var token=stop.Token;
                var hash=await Task.Run(()=>Updates.Download(release,stage,progress,token),token);
                token.ThrowIfCancellationRequested();
                status.Text="正在保存配置…";
                Save();await writes;
                token.ThrowIfCancellationRequested();
                if(writeError!=null){Notice("保存配置失败，已停止更新。\n"+writeError);OpenPage(release.Page);return;}
                status.Text="正在准备重启…";
                await UpdateInstaller.Start(release,stage,hash,token);
                stage=null;
                window.DialogResult=true;
            }
            catch(OperationCanceledException) when(stop.IsCancellationRequested){}
            catch(Exception ex)
            {
                Debug.WriteLine(ex);
                if(!stop.IsCancellationRequested)OpenPage(release?.Page??Updates.Releases);
            }
            finally
            {
                if(stage!=null)
                    try{File.Delete(stage);}catch(Exception ex){Debug.WriteLine(ex.Message);}
                if(window.IsVisible)window.Close();
            }
        };
        try
        {
            if(Dialog(window.ShowDialog)==true)Shutdown();
            else if(message!=null&&!quitting)Notice(message);
        }
        finally{updating=false;}
    }
}
