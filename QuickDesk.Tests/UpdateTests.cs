using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using QuickDesk;

partial class Program
{
    sealed class Feed(Func<HttpRequestMessage,HttpResponseMessage> reply):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            =>Task.FromResult(reply(request));
    }

    static async Task UpdateTests()
    {
        Check(Updates.Parse("v1.10.0").Version>Updates.Parse("V1.9.9").Version&&
            Updates.Parse("1.0").Version==Updates.Parse("v1.0.0.0").Version,"numeric versions and zero padding");
        Check(Throws(()=>Updates.Parse("v2.0.0-beta"))&&Throws(()=>Updates.Parse("1.0/other"))&&!Updates.CanInstall,
            "reject unsafe tags and prevent replacing a development host");
        byte[] bytes=[1,2,3,4];
        string hash=Convert.ToHexString(SHA256.HashData(bytes));
        var token=CancellationToken.None;
        using var api=new HttpClient(new Feed(_=>new(){Content=new StringContent(
            $$"""{"tag_name":"v2.1.0","assets":[{"name":"other.exe","digest":"wrong"},{"name":"QuickDesk.exe","digest":"sha256:{{hash}}"}]}""")}));
        var release=await Updates.Latest(token,api);
        Check(release.Digest=="sha256:"+hash&&release.Page==Updates.Releases+"/tag/v2.1.0","select QuickDesk.exe and matching release page");
        using var web=new HttpClient(new Feed(req=>req.RequestUri!.AbsoluteUri switch{
            "https://api.github.com/repos/afeichuanqi/QuickDesk/releases/latest"=>new(HttpStatusCode.Forbidden),
            Updates.Releases+"/latest"=>new(){RequestMessage=new(HttpMethod.Get,release.Page)},
            Updates.Releases+"/expanded_assets/v2.1.0"=>new(){Content=new StringContent(
                $"""<clipboard-copy aria-label="Copy to clipboard digest for QuickDesk.exe" type="button" value="sha256:{hash}">""")},
            Updates.Releases+"/download/v2.1.0/QuickDesk.exe"=>new(){Content=new ByteArrayContent(bytes)},
            _=>throw new Exception("Unexpected request "+req.RequestUri)
        }));
        var fallback=await Updates.Latest(token,web);
        string file=Path.Combine(Product.Root,"download.tmp");
        var progress=new Progress<int>();
        Check(fallback.Tag==release.Tag&&await Updates.Download(fallback,file,progress,token,web)==hash&&
            File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes),"API rate limit falls back to release redirect and verified download");
        File.Delete(file);
        bool rejected=false;
        try{await Updates.Download(release with{Digest="sha256:"+new string('0',64)},file,progress,token,web);}
        catch(InvalidDataException){rejected=true;}
        finally{File.Delete(file);}
        Check(rejected,"digest mismatch blocks installation");
    }

    // Explicit opt-in only. Never execute the downloaded asset.
    static async Task<int> CheckLiveRelease()
    {
        var release=await Updates.Latest(CancellationToken.None);
        Console.WriteLine(release.Page);
        var file=Path.Combine(Path.GetTempPath(),Path.GetRandomFileName());
        try
        {
            var hash=await Updates.Download(release,file,new Progress<int>(),CancellationToken.None);
            Console.WriteLine($"Verified {new FileInfo(file).Length} bytes, SHA256 {hash}");
            return 0;
        }
        finally{File.Delete(file);}
    }
}
