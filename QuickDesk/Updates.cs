using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace QuickDesk;

sealed record Release(string Tag,Version Version,string? Digest)
{
    public string Page=>Updates.Releases+"/tag/"+Tag;
    public string Download=>Updates.Releases+"/download/"+Tag+"/QuickDesk.exe";
}

static class Updates
{
    public const string Releases="https://github.com/afeichuanqi/QuickDesk/releases";
    const string Api="https://api.github.com/repos/afeichuanqi/QuickDesk/releases/latest";
    static readonly HttpClient client=new(){DefaultRequestHeaders={UserAgent={new("QuickDesk",Product.Version.ToString(3))}}};
    // Only replace a standalone executable, never a development apphost or dotnet.exe.
#pragma warning disable IL3000 // Bundled assemblies intentionally have an empty Location.
    public static bool CanInstall=>typeof(Product).Assembly.Location.Length==0&&Environment.ProcessPath!=null;
#pragma warning restore IL3000

    internal static Release Parse(string tag,string? digest=null)
    {
        if(!Regex.IsMatch(tag,@"\A[vV]?[0-9]+(?:\.[0-9]+){1,3}\z")||
            !Version.TryParse(tag.TrimStart('v','V'),out var v))
            throw new InvalidDataException("无法识别发布版本。");
        return new(tag,new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision)),digest);
    }

    // A cached /latest redirect can keep pointing to an older tag after a new release.
    static HttpRequestMessage LatestRequest(string url)=>new(HttpMethod.Get,$"{url}?check={Guid.NewGuid():N}")
    {
        Headers={CacheControl=new(){NoCache=true,NoStore=true}}
    };

    public static async Task<Release> Latest(CancellationToken stop,HttpClient? http=null)
    {
        http??=client;
        Release? apiRelease=null;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var request=LatestRequest(Api);
            using var response=await http.SendAsync(request,timeout.Token);
            response.EnsureSuccessStatusCode();
            using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            var root=doc.RootElement;
            string? digest=null;
            foreach(var asset in root.GetProperty("assets").EnumerateArray())
                if(asset.GetProperty("name").GetString()=="QuickDesk.exe"&&asset.TryGetProperty("digest",out var hash))
                    digest=hash.GetString();
            apiRelease=Parse(root.GetProperty("tag_name").GetString()??"",digest);
            if(apiRelease.Version>Product.Version)return apiRelease;
        }
        catch(Exception e) when(!stop.IsCancellationRequested&&e is HttpRequestException or OperationCanceledException or JsonException)
        {
            Debug.WriteLine(e.Message);
        }
        // Check the public redirect on API rate limits and before reporting no update.
        try
        {
            using var fallback=CancellationTokenSource.CreateLinkedTokenSource(stop);
            fallback.CancelAfter(TimeSpan.FromSeconds(10));
            using var request=LatestRequest(Releases+"/latest");
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,fallback.Token);
            response.EnsureSuccessStatusCode();
            var url=response.RequestMessage!.RequestUri!.GetLeftPart(UriPartial.Path);
            const string prefix=Releases+"/tag/";
            if(!url.StartsWith(prefix,StringComparison.Ordinal))throw new InvalidDataException();
            var redirected=Parse(url[prefix.Length..]);
            return apiRelease!=null&&apiRelease.Version>=redirected.Version?apiRelease:redirected;
        }
        catch(Exception e) when(apiRelease!=null&&!stop.IsCancellationRequested&&e is HttpRequestException or OperationCanceledException or InvalidDataException)
        {
            return apiRelease;
        }
    }

    static async Task<string> GetHash(Release release,HttpClient http,CancellationToken stop)
    {
        string? digest=release.Digest;
        if(digest==null)
        {
            var html=await http.GetStringAsync(Releases+"/expanded_assets/"+release.Tag,stop);
            digest=Regex.Match(html,@"aria-label=""Copy to clipboard digest for QuickDesk\.exe""[^>]*\bvalue=""(sha256:[a-fA-F0-9]{64})""").Groups[1].Value;
        }
        if(!Regex.IsMatch(digest,@"\Asha256:[a-fA-F0-9]{64}\z"))throw new InvalidDataException("缺少更新文件校验值。");
        return digest[7..];
    }

    public static async Task<string> Download(Release release,string path,IProgress<int> progress,CancellationToken stop,HttpClient? http=null)
    {
        http??=client;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token=timeout.Token;
        var expected=await GetHash(release,http,token);
        using var response=await http.GetAsync(release.Download,HttpCompletionOption.ResponseHeadersRead,token);
        response.EnsureSuccessStatusCode();
        var size=response.Content.Headers.ContentLength;
        await using var input=await response.Content.ReadAsStreamAsync(token);
        await using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer=new byte[81920];
        int read,percent=-1;
        while((read=await input.ReadAsync(buffer,token))!=0)
        {
            if(output.Position+read>512L*1024*1024)throw new InvalidDataException("更新文件过大。");
            hash.AppendData(buffer,0,read);
            await output.WriteAsync(buffer.AsMemory(0,read),token);
            if(size>0&&percent!=output.Position*100/size.Value)
                progress.Report(percent=(int)(output.Position*100/size.Value));
        }
        if(output.Length==0||!expected.Equals(Convert.ToHexString(hash.GetHashAndReset()),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新文件校验失败。");
        return expected;
    }
}
