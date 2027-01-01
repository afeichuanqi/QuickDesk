namespace QuickDesk;

static class UpdateInstaller
{
    // Windows locks the running executable. A separate process waits for a clean exit
    // and checks the staged bytes again before replacing the file on the same volume.
    const string Install="""
        $ErrorActionPreference='Stop'
        $exe=$env:QD_TARGET
        $file=$env:QD_STAGE
        $backup=$file+'.bak'
        $page=$env:QD_PAGE
        $arguments=[string]$env:QD_ARGS
        $parent=Get-Process -Id $env:QD_PID -ErrorAction SilentlyContinue
        [Console]::WriteLine('ready')
        if ([Console]::ReadLine() -ne 'install') { exit 1 }
        if ($parent -and !$parent.WaitForExit(30000)) {
            [IO.File]::Delete($file)
            Start-Process $page
            exit 1
        }
        try {
            $sha=[Security.Cryptography.SHA256]::Create()
            $stream=[IO.File]::OpenRead($file)
            try { $digest=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
            finally { $stream.Dispose(); $sha.Dispose() }
            if ($digest -ne $env:QD_HASH) { throw 'Invalid digest' }
            [IO.File]::Replace($file,$exe,$backup)
            try {
                $app=[Diagnostics.Process]::Start($exe,$arguments)
                if ($app.WaitForExit(1500) -and $app.ExitCode -ne 0) { throw 'Startup failed' }
            } catch {
                [IO.File]::Replace($backup,$exe,$file)
                throw
            }
            Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue
        } catch {
            try { Start-Process $page }
            finally { if (Test-Path -LiteralPath $exe) { [Diagnostics.Process]::Start($exe,$arguments) | Out-Null } }
            exit 1
        } finally {
            Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue
        }
        """;

    internal static ProcessStartInfo Command(string exe,string stage,string hash,string page,string? data,int pid)
    {
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe")){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory,
            RedirectStandardInput=true,RedirectStandardOutput=true,
            ArgumentList={"-NoLogo","-NoProfile","-NonInteractive","-Command",Install}
        };
        // Never interpolate user paths into PowerShell source.
        info.Environment["QD_PID"]=pid.ToString();
        info.Environment["QD_TARGET"]=exe;
        info.Environment["QD_STAGE"]=stage;
        info.Environment["QD_HASH"]=hash;
        info.Environment["QD_PAGE"]=page;
        info.Environment["QD_ARGS"]=data==null?"":"--data \""+Path.Combine(data,".")+"\"";
        return info;
    }

    public static async Task Start(Release release,string stage,string hash,CancellationToken stop)
    {
        var version=FileVersionInfo.GetVersionInfo(stage);
        if(version.OriginalFilename!="QuickDesk.dll"&&version.OriginalFilename!="QuickDesk.exe"||
            new Version(version.FileMajorPart,version.FileMinorPart,version.FileBuildPart,version.FilePrivatePart)!=release.Version)
            throw new InvalidDataException("更新文件与发布版本不匹配。");
        var data=Environment.GetCommandLineArgs() is [_, "--data",_]?Product.Root:null;
        var command=Command(Environment.ProcessPath!,stage,hash,release.Page,data,Environment.ProcessId);
        using var helper=Process.Start(command)??throw new IOException("无法启动更新。");
        // Keep QuickDesk open if Windows blocks the helper or the user cancels.
        using var input=helper.StandardInput;
        using var output=helper.StandardOutput;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        if(await output.ReadLineAsync(timeout.Token)!="ready")throw new IOException("更新程序未就绪。");
        stop.ThrowIfCancellationRequested();
        input.WriteLine("install");
    }
}
