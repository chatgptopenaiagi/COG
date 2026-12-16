using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cog;

// Never trust a resolved URL just because the page that contained it was trusted.
// A redirect can change origins. No credentials, cookies or GitHub tokens are sent.
public sealed class PackageTransport
{
    static readonly HashSet<string> Hosts=new(StringComparer.OrdinalIgnoreCase)
    {
        "releases.openai.com","api.github.com","github.com","raw.githubusercontent.com",
        "objects.githubusercontent.com","release-assets.githubusercontent.com","registry.npmjs.org",
        "nodejs.org","storage.googleapis.com","services.gradle.org","downloads.gradle.org","dl.google.com",
        "developer.android.com","www.python.org","go.dev","builds.dotnet.microsoft.com","www.sqlite.org","sqlite.org",
        "static.rust-lang.org","download.visualstudio.microsoft.com","aka.ms"
    };
    static readonly HttpClient Default=new(new SocketsHttpHandler
    {
        AllowAutoRedirect=false, UseCookies=false, ConnectTimeout=TimeSpan.FromSeconds(12),
        PooledConnectionLifetime=TimeSpan.FromMinutes(5), MaxConnectionsPerServer=8
    }){Timeout=Timeout.InfiniteTimeSpan};
    readonly HttpClient client;
    public PackageTransport(HttpClient? client=null)=>this.client=client??Default;
    public static Uri Check(Uri url)
    {
        if(!url.IsAbsoluteUri || url.Scheme!="https" || !url.IsDefaultPort || url.UserInfo.Length!=0 ||
            !Hosts.Contains(url.IdnHost) || url.IdnHost=="aka.ms" &&
            !Regex.IsMatch(url.AbsoluteUri,@"\Ahttps://aka\.ms/vs/(?:[0-9]{1,3}/)?stable/channel\z"))
            throw new InvalidDataException("This download is outside the supported publisher hosts.");
        return url;
    }
    public static string Digest(string digest)
    {
        if(!Regex.IsMatch(digest,@"\A(?:(?:sha256|sha3-256):[a-f0-9]{64}|sha512:[a-f0-9]{128})\z",RegexOptions.IgnoreCase))
            throw new InvalidDataException("No supported upstream checksum was supplied.");
        return digest.ToLowerInvariant();
    }
    static bool Retryable(HttpRequestException ex)=>ex.StatusCode is null or HttpStatusCode.RequestTimeout
        or HttpStatusCode.TooManyRequests || (int)ex.StatusCode>=500;
    async Task<HttpResponseMessage> Open(Uri url,HttpMethod method,RangeHeaderValue? range,CancellationToken cancel)
    {
        for(int hops=0;hops<6;hops++)
        {
            using var request=new HttpRequestMessage(method,Check(url));
            request.Headers.UserAgent.ParseAdd("COG-Windows/3.0");
            request.Headers.Range=range;
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(25));
            var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,limit.Token);
            if((int)response.StatusCode is <300 or >=400)return response;
            using(response)
            {
                if(response.Headers.Location is not {} next)throw new InvalidDataException("The publisher returned an incomplete redirect.");
                url=new Uri(url,next);
            }
        }
        throw new InvalidDataException("Too many redirects from the publisher.");
    }
    public async Task<string> Text(string address,CancellationToken token,int max=8_388_608)
    {
        for(int attempt=0;;attempt++)
        {
            try
            {
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(TimeSpan.FromSeconds(30));
                using var response=await Open(new Uri(address),HttpMethod.Get,null,limit.Token);
                response.EnsureSuccessStatusCode();
                await response.Content.LoadIntoBufferAsync(max,limit.Token);
                return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(limit.Token));
            }
            catch(HttpRequestException ex) when(attempt<2 && Retryable(ex)){await Task.Delay(350*(attempt+1),token);}
            catch(OperationCanceledException) when(!token.IsCancellationRequested)
            {throw new TimeoutException("Package information timed out. Check your network or proxy, then retry.");}
        }
    }
    public async Task<JsonElement> Json(string url,CancellationToken token) =>
        JsonSerializer.Deserialize<JsonElement>(await Text(url,token));
    public async Task<long?> Length(Uri url,CancellationToken token)
    {
        try
        {
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(12));
            using var response=await Open(url,HttpMethod.Get,new RangeHeaderValue(0,0),limit.Token);
            if(!response.IsSuccessStatusCode)return null;
            return response.StatusCode==HttpStatusCode.PartialContent ? response.Content.Headers.ContentRange?.Length :
                response.Content.Headers.ContentLength;
        }
        catch(HttpRequestException){return null;}
        catch(OperationCanceledException) when(!token.IsCancellationRequested){return null;}
    }
    public static async Task Verify(string path,Payload item,CancellationToken cancel)
    {
        string digest=Digest(item.Digest);
        await using var file=File.OpenRead(path);
        if(file.Length==0 || item.Bytes!=null && file.Length!=item.Bytes)
            throw new InvalidDataException("Download length does not match the publisher. Retry the download.");
        byte[] actual=digest.Split(':')[0] switch
        {
            "sha512"=>await SHA512.HashDataAsync(file,cancel),
            "sha3-256" when SHA3_256.IsSupported=>await SHA3_256.HashDataAsync(file,cancel),
            "sha3-256"=>throw new NotSupportedException("SHA3-256 verification is unavailable on this Windows build. Use a verified package manager."),
            "sha256"=>await SHA256.HashDataAsync(file,cancel),
            _=>throw new InvalidDataException("Unsupported publisher digest.")
        };
        if(!CryptographicOperations.FixedTimeEquals(actual,Convert.FromHexString(item.Hash)))
            throw new InvalidDataException("Package checksum mismatch. The download was rejected.");
    }
    public static void CheckSpace(string folder,long bytes,Func<string,long>? free=null)
    {
        long available=free?.Invoke(folder)??new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
        if(bytes<0 || available<bytes) throw new IOException("Insufficient disk space. Choose a different installation location or free space and retry.");
    }
    internal static string CachePath(string cache,Payload item)
    {
        Digest(item.Digest);
        return Path.Combine(cache,item.Hash+(item.NpmLocation!=null?".tgz":".package"));
    }
    public async Task<string> Download(ToolId id,Payload item,string cache,IProgress<InstallProgress>? progress,CancellationToken cancel)
    {
        Check(item.Url);
        var file=CachePath(cache,item);
        var partial=file+".part";
        InstallFiles.DirectorySafe(cache);
        InstallFiles.NoLink(file); InstallFiles.NoLink(partial);
        if(File.Exists(file))
        {
            try
            {
                await Verify(file,item,cancel);
                progress?.Report(new(id,InstallStage.Verifying,"Verified cached "+item.Name));
                return file;
            }
            catch(InvalidDataException){File.Delete(file);}
        }
        for(int attempt=1;;attempt++)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                long offset=File.Exists(partial)?new FileInfo(partial).Length:0;
                if(offset>0 && item.Bytes!=null && offset>=item.Bytes)
                {
                    if(offset>item.Bytes){File.Delete(partial);offset=0;}
                }
                if(offset==0 || offset!=item.Bytes)
                {
                    using var response=await Open(item.Url,HttpMethod.Get,offset==0?null:new RangeHeaderValue(offset,null),cancel);
                    if(response.StatusCode==HttpStatusCode.RequestedRangeNotSatisfiable && offset>0 && attempt<3)
                    {File.Delete(partial);continue;}
                    response.EnsureSuccessStatusCode();
                    var range=response.Content.Headers.ContentRange;
                    if(response.StatusCode==HttpStatusCode.PartialContent)
                    {
                        if(range?.From!=offset || range.Unit!="bytes") throw new InvalidDataException("The publisher returned an invalid download range.");
                    }
                    else offset=0;
                    long? total=range?.Length??response.Content.Headers.ContentLength+offset??item.Bytes;
                    if(total is <=0 or >8_589_934_592L || total!=null && item.Bytes!=null && total!=item.Bytes)
                        throw new InvalidDataException("The published package size changed. Refresh the installation plan.");
                    CheckSpace(cache,Math.Max(0,(total??16_777_216L)-offset));
                    await Transfer(response,id,partial,item.Name,offset,total,progress,cancel);
                }
                progress?.Report(new(id,InstallStage.Verifying,item.Name+" · "+item.Proof));
                await Verify(partial,item,cancel);
                File.Move(partial,file);
                return file;
            }
            catch(InvalidDataException){if(File.Exists(partial))File.Delete(partial);throw;}
            catch(Exception e) when(!cancel.IsCancellationRequested && attempt<3 &&
                (e is HttpRequestException http && Retryable(http) || e is OperationCanceledException or HttpIOException))
            {
                progress?.Report(new(id,InstallStage.Downloading,$"Connection interrupted. Retry {attempt} of 2"));
                await Task.Delay(TimeSpan.FromSeconds(attempt),cancel);
            }
            catch(OperationCanceledException) when(!cancel.IsCancellationRequested)
            {throw new TimeoutException("Download stalled. The partial transfer is saved for retry.");}
        }
    }
    static async Task Transfer(HttpResponseMessage response,ToolId id,string partial,string name,long offset,
        long? total,IProgress<InstallProgress>? progress,CancellationToken cancel)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(45));
        await using var input=await response.Content.ReadAsStreamAsync(limit.Token);
        await using var output=new FileStream(partial,offset==0?FileMode.Create:FileMode.Append,
            FileAccess.Write,FileShare.None,131072,FileOptions.Asynchronous|FileOptions.SequentialScan);
        if(output.Length!=offset)throw new IOException("Another download is using the temporary file.");
        long received=offset,last=-250;
        var clock=Stopwatch.StartNew();
        var buffer=new byte[131072];
        while(true)
        {
            limit.CancelAfter(TimeSpan.FromSeconds(45));
            int n=await input.ReadAsync(buffer,limit.Token);
            received+=n;
            if(received>(total??8_589_934_592L))throw new InvalidDataException("Download exceeds the expected length.");
            if(n>0)await output.WriteAsync(buffer.AsMemory(0,n),limit.Token);
            if(clock.ElapsedMilliseconds-last>=150 || n==0)
            {
                last=clock.ElapsedMilliseconds;
                double speed=(received-offset)/Math.Max(0.1,clock.Elapsed.TotalSeconds);
                progress?.Report(new(id,InstallStage.Downloading,name,received,total,speed,
                    total is long bytes && speed>0 ? TimeSpan.FromSeconds(Math.Min(1e8,(bytes-received)/speed)) : null));
            }
            if(n==0)break;
        }
        if(total!=null && received!=total)throw new HttpRequestException("Incomplete download.");
        await output.FlushAsync(cancel);
    }
}
