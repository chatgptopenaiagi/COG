using System.IO.Compression;

namespace Cog;

public sealed record InstallBudget(long DownloadBytes,long SavedBytes,long WorkingBytes,long MinimumBytes,bool SizesKnown)
{
    public long AdditionalBytes=>checked(WorkingBytes+DownloadBytes);
    const long Allowance=16*1024*1024;

    // When the publisher supplies a ZIP, use its verified central directory and
    // reserve space for filesystem allocation. Check again immediately before extraction.
    public static long ExpandedZip(ZipArchive zip,CancellationToken cancel)
    {
        if(zip.Entries.Count is 0 or >250000)throw new InvalidDataException("Archive exceeds the extraction limits.");
        long total=0;
        foreach(var entry in zip.Entries)
        {
            cancel.ThrowIfCancellationRequested();
            long size=entry.Length;
            if(size<0 || size>12L*1024*1024*1024-total)
                throw new InvalidDataException("Archive exceeds the extraction limits.");
            total+=size;
        }
        return checked(total+zip.Entries.Count*4096L);
    }
    public static async Task<InstallBudget> Measure(InstallPlan plan,string cache,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if(Directory.Exists(cache))InstallFiles.DirectorySafe(cache);
        var counted=new HashSet<string>(Discovery.Paths);
        long download=0,cached=0,working=0,minimum=0;
        bool known=true;
        foreach(var entry in plan.Changes)
        {
            var release=entry.Release!;
            if(release.Format is PackageFormat.WinGet or PackageFormat.BuildTools)known=false;
            working+=Allowance;
            minimum+=Allowance;
            foreach(var payload in release.Files)
            {
                cancel.ThrowIfCancellationRequested();
                string path=PackageTransport.CachePath(cache,payload);
                long? actual=null,expanded=payload.Unpacked;
                if(File.Exists(path))
                {
                    InstallFiles.NoLink(path);
                    await using var saved=File.OpenRead(path);
                    try
                    {
                        await PackageTransport.Verify(path,payload,cancel);
                        actual=saved.Length;
                    }
                    catch(InvalidDataException){ /* A changed cache entry must be downloaded again. */ }
                    if(actual!=null && release.Format==PackageFormat.Zip)
                    {
                        using var zip=new ZipArchive(saved,ZipArchiveMode.Read,true);
                        expanded=ExpandedZip(zip,cancel);
                    }
                }
                if(counted.Add(path))
                {
                    if(actual.HasValue)cached=checked(cached+actual.Value);
                    else if(payload.Bytes is {} n)download=checked(download+n);
                    else known=false;
                }
                long basis=actual??payload.Bytes??Allowance;
                if(release.Format is PackageFormat.Executable or PackageFormat.Setup)expanded=basis;
                long estimate=checked(expanded??4*basis);
                working=checked(working+estimate);
                // A compression ratio is an estimate, never a hard barrier to
                // downloading a ZIP. The actual archive size is enforced later.
                minimum=checked(minimum+(release.Format==PackageFormat.Zip && expanded==null?0:estimate));
            }
        }
        return new(download,cached,working,minimum,known);
    }
    public void Check(string cache,string runtimeLocation)
    {
        PackageTransport.CheckSpace(cache,DownloadBytes);
        bool sameDrive=Discovery.Paths.Equals(Path.GetPathRoot(runtimeLocation),Path.GetPathRoot(cache));
        PackageTransport.CheckSpace(runtimeLocation,checked(MinimumBytes+(sameDrive?DownloadBytes:0)));
    }
}
