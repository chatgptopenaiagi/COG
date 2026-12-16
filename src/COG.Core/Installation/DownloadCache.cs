using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Cog;

// Completed downloads use a content hash as the leaf name. A matching local
// hash establishes which bytes we can discard, not who published the file.
public sealed class DownloadCache(InstallStore store)
{
    public sealed record Entry(string Name,long Bytes,long Modified);
    public sealed record Review(string Folder,Entry[] Items,int Retained)
    {
        public long Bytes=>Items.Sum(i=>i.Bytes);
    }

    // Open the file itself, without following a reparse point. Delete only
    // through this exclusive handle after checking the path and content again.
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFile(string path,uint access,uint sharing,nint security,uint disposition,uint flags,nint template);
    [DllImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool SetFileInformationByHandle(SafeFileHandle file,int info,ref byte value,uint size);
    const uint Read=0x80000000,Delete=0x10000,OpenExisting=3,OpenReparsePoint=0x00200000,SequentialScan=0x08000000;
    const int FileDispositionInfo=4;
    static readonly Regex Package=new(@"\A(?:[a-f0-9]{64}|[a-f0-9]{128})\.(?:package|tgz)\z",RegexOptions.CultureInvariant);

    void Guard()
    {
        if(!Discovery.Paths.Equals(store.Cache,Path.Combine(store.Root,"downloads")))
            throw new InvalidOperationException("COG can only clear its private download folder.");
        if(store.Pending()!=null)
            throw new InvalidOperationException("Recover the interrupted setup before clearing downloads.");
        if(Directory.Exists(store.Cache))InstallFiles.DirectorySafe(store.Cache);
    }

    async Task<Entry?> Inspect(string name,Entry? approved,CancellationToken cancel)
    {
        if(!Package.IsMatch(name))return null;
        string path=InstallFiles.Child(store.Cache,name);
        using var file=CreateFile(@"\\?\"+path,approved==null?Read:Read|Delete,0,0,OpenExisting,OpenReparsePoint|SequentialScan,0);
        if(file.IsInvalid || (File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.ReadOnly))!=0 ||
            !Discovery.Paths.Equals(InstallFiles.PhysicalPath(file),path))return null;
        using var input=new FileStream(file,FileAccess.Read,131072);
        var item=new Entry(name,input.Length,File.GetLastWriteTimeUtc(file).Ticks);
        if(item.Bytes<=0 || item.Bytes>8_589_934_592L || approved!=null && approved!=item)return null;

        var hash=Convert.FromHexString(name[..name.IndexOf('.')]);
        byte[] actual=hash.Length==64?await SHA512.HashDataAsync(input,cancel):await SHA256.HashDataAsync(input,cancel);
        if(hash.Length==32 && !actual.SequenceEqual(hash) && SHA3_256.IsSupported)
        {
            input.Position=0;
            actual=await SHA3_256.HashDataAsync(input,cancel);
        }
        if(!hash.SequenceEqual(actual))return null;
        cancel.ThrowIfCancellationRequested();
        byte remove=1;
        if(approved!=null && !SetFileInformationByHandle(file,FileDispositionInfo,ref remove,1))return null;
        return item;
    }

    public Task<Review> Preview(CancellationToken cancel)=>Evaluate(null,cancel);
    public Task<Review> Clear(Review approved,CancellationToken cancel)=>Evaluate(approved,cancel);
    async Task<Review> Evaluate(Review? approved,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        using var guard=store.Acquire();
        Guard();
        if(approved!=null && !Discovery.Paths.Equals(approved.Folder,store.Cache))
            throw new InvalidOperationException("The private download location changed. Review it again.");
        var selected=approved?.Items.ToDictionary(i=>i.Name,StringComparer.Ordinal);
        var results=new List<Entry>();
        int other=0;
        if(Directory.Exists(store.Cache))
        {
            // Snapshot the names first to avoid skipping entries during removal.
            foreach(var path in Directory.GetFiles(store.Cache))
            {
                cancel.ThrowIfCancellationRequested();
                string name=Path.GetFileName(path);
                Entry? request=selected?.GetValueOrDefault(name);
                if(selected!=null && request==null){other++;continue;}
                try
                {
                    if(await Inspect(name,request,cancel) is {} item)results.Add(item);
                    else other++;
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException){other++;}
            }
        }
        return new(store.Cache,[..results],other);
    }
}
