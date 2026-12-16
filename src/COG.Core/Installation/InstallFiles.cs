using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Cog;

public static class InstallFiles
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder buffer,uint length,uint flags);
    internal static string PhysicalPath(SafeFileHandle handle)
    {
        var buffer=new StringBuilder(32768);
        uint count=GetFinalPathNameByHandle(handle,buffer,(uint)buffer.Capacity,0);
        if(count==0 || count>=buffer.Capacity)throw new IOException();
        string result=buffer.ToString();
        return result.StartsWith(@"\\?\") ? result[4..] : result;
    }
    static readonly Regex Reserved=new(@"^(CON|AUX|NUL|PRN|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³])(?:\..*)?$",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    public static void NoLink(string path)
    {
        try
        {
            if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("A linked file or folder was found in the installation path.");
        }
        catch(FileNotFoundException){}
        catch(DirectoryNotFoundException){}
    }
    public static void DirectorySafe(string folder)
    {
        if(!Path.IsPathFullyQualified(folder) || Path.GetPathRoot(folder)!.Length!=3 || folder.Contains(';'))
            throw new InvalidDataException("Use an absolute local installation folder without semicolons.");
        var current=new DirectoryInfo(folder);
        for(var dir=current;dir!=null;dir=dir.Parent)NoLink(dir.FullName);
        if(!current.Exists)LocalData.SecureDirectory(current.FullName);
        NoLink(current.FullName);
    }
    public static string Child(string root,string relative)
    {
        var name=relative.Replace('/','\\').TrimEnd('\\');
        if(name.Length==0 || Path.IsPathRooted(name) || name.Split('\\').Any(part=>
            part.Length is 0 or >255 || part.EndsWith(' ') || part.EndsWith('.') ||
            part.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || Reserved.IsMatch(part)))
            throw new InvalidDataException("Unsafe package path. Extraction stopped.");
        var folder=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var result=Path.GetFullPath(name,folder);
        if(!result.StartsWith(folder+"\\",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A package entry points outside its installation folder.");
        return result;
    }
    public static IEnumerable<string> Contents(string root)
    {
        NoLink(root);
        var todo=new Stack<string>();todo.Push(root);
        while(todo.TryPop(out var dir))
            foreach(var file in Directory.EnumerateFileSystemEntries(dir))
            {
                NoLink(file);
                if(Directory.Exists(file))todo.Push(file);
                else yield return file;
            }
    }
    public static void DeleteOwned(string parent,string folder)
    {
        string path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if(!Discovery.Paths.Equals(Path.GetDirectoryName(path),Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent))) ||
            !Guid.TryParseExact(Path.GetFileName(path),"N",out _))throw new InvalidOperationException("The selected directory is not a COG-owned version.");
        if(!Directory.Exists(path))return;
        DirectorySafe(parent);
        // A probe might have left a live SQLite journal in an isolated home.
        // Leave the entire folder in place rather than unlinking that journal.
        foreach(var file in Contents(path))CheckPayloadFile(file);
        Directory.Delete(path,true);
    }
    static void CheckPayloadFile(string path)
    {
        if(path.EndsWith("-wal",StringComparison.OrdinalIgnoreCase) || path.EndsWith("-shm",StringComparison.OrdinalIgnoreCase) ||
           Discovery.Paths.Equals(Path.GetFileName(path),"auth.json"))
            throw new InvalidDataException("Protected session or authentication state found. This directory was retained.");
    }
    public static async Task<string> Hash(string path,CancellationToken cancel)
    {
        await using var file=File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file,cancel));
    }
    public static async Task<string> Fingerprint(string folder,CancellationToken cancel)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var path in Contents(folder).Order(StringComparer.Ordinal))
        {
            cancel.ThrowIfCancellationRequested();
            CheckPayloadFile(path);
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(folder,path)+"\0"));
            await using var file=File.OpenRead(path);
            hash.AppendData(await SHA256.HashDataAsync(file,cancel));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
    // Always use a new directory. No links, device nodes, alternate streams, duplicate files,
    // implicit overwrites, absolute paths or publisher-supplied ACLs. Bound expanded sizes.
    public static async Task Extract(string archive,string folder,PackageFormat format,CancellationToken cancel,
        long maxBytes=12L*1024*1024*1024,bool validateOnly=false)
    {
        if(!validateOnly)
        {
            if(Directory.Exists(folder) || File.Exists(folder))throw new IOException("Staging directory already exists.");
            DirectorySafe(folder);
        }
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int count=0;
        async Task Entry(string name,long length,bool directory,Stream? input)
        {
            cancel.ThrowIfCancellationRequested();
            if(++count>250000 || length<0 || (maxBytes-=length)<0)
                throw new InvalidDataException("Archive exceeds the extraction limits.");
            string path=Child(folder,name);
            if(!directory && !seen.Add(path))throw new InvalidDataException("Duplicate package file.");
            if(validateOnly)return;
            Directory.CreateDirectory(directory?path:Path.GetDirectoryName(path)!);
            if(directory)return;
            await using var target=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous);
            if(input!=null)
            {
                var buffer=System.Buffers.ArrayPool<byte>.Shared.Rent(65536);
                try
                {
                    long remaining=length;
                    while(remaining>0)
                    {
                        int n=await input.ReadAsync(buffer.AsMemory(0,(int)Math.Min(buffer.Length,remaining)),cancel);
                        if(n==0)throw new InvalidDataException("Truncated archive member.");
                        await target.WriteAsync(buffer.AsMemory(0,n),cancel);
                        remaining-=n;
                    }
                    if(await input.ReadAsync(buffer.AsMemory(0,1),cancel)>0)throw new InvalidDataException("Oversized archive member.");
                }
                finally{System.Buffers.ArrayPool<byte>.Shared.Return(buffer);}
            }
            if(target.Length!=length)throw new InvalidDataException("Truncated archive.");
        }
        await using var stream=File.OpenRead(archive);
        if(format==PackageFormat.Zip)
        {
            using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
            if(!validateOnly)PackageTransport.CheckSpace(folder,InstallBudget.ExpandedZip(zip,cancel)+16*1024*1024);
            foreach(var member in zip.Entries)
            {
                int type=(member.ExternalAttributes>>16)&0xf000;
                if(type is not (0 or 0x4000 or 0x8000) || (member.ExternalAttributes&(int)FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Unexpected link or special file in ZIP.");
                await using var input=member.Open();
                await Entry(member.FullName,member.Length,member.Name.Length==0,input);
            }
        }
        else if(format is PackageFormat.TarGz or PackageFormat.NpmTree)
        {
            await using var gzip=new GZipStream(stream,CompressionMode.Decompress);
            await using var tar=new TarReader(gzip);
            while(await tar.GetNextEntryAsync(cancellationToken:cancel) is {} item)
            {
                if(item.EntryType is not (TarEntryType.Directory or TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                    throw new InvalidDataException("Unexpected link or special file in tar archive.");
                string name=item.Name;
                if(name.StartsWith("./",StringComparison.Ordinal))name=name[2..];
                if(name=="" && item.EntryType==TarEntryType.Directory)continue;
                if(format==PackageFormat.NpmTree && !name.StartsWith("package/",StringComparison.Ordinal))
                    throw new InvalidDataException("Unexpected npm archive layout.");
                await Entry(name,item.Length,item.EntryType==TarEntryType.Directory,item.DataStream);
            }
        }
        else throw new InvalidDataException("Unknown archive format.");
        if(seen.Count==0)throw new InvalidDataException("Package contains no files.");
    }
}

internal static class WindowsTrust
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileInfoNative { public uint Size; public IntPtr Path,File,Subject; }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData
    {
        public uint Size;
        public IntPtr Policy,Sip;
        public uint Ui,Revocation,Choice;
        public IntPtr File;
        public uint State;
        public IntPtr StateData,Url;
        public uint ProviderFlags,Context;
        public IntPtr SignatureSettings;
    }
    [DllImport("wintrust.dll",ExactSpelling=true,PreserveSig=true)]
    static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);
    [DllImport("wintrust.dll")] static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport("wintrust.dll")] static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data,uint index,bool counter,uint counterIndex);
    [DllImport("wintrust.dll")] static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer,uint index);
    [StructLayout(LayoutKind.Sequential)] struct ProviderCert { public uint Size; public IntPtr Certificate; }
    public static void Verify(string path,params string[] publishers)
    {
        Guid action=new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        var file=new FileInfoNative {Size=(uint)Marshal.SizeOf<FileInfoNative>(),Path=Marshal.StringToCoTaskMemUni(path)};
        var data=new TrustData { Size=(uint)Marshal.SizeOf<TrustData>(),Ui=2,Choice=1,
            File=Marshal.AllocCoTaskMem((int)file.Size), State=1, ProviderFlags=0x1000|0x80 };
        try
        {
            Marshal.StructureToPtr(file,data.File,false);
            if(WinVerifyTrust(new IntPtr(-1),ref action,ref data)!=0)
                throw new InvalidDataException("Windows could not verify the package's Authenticode signature.");
            var provider=WTHelperProvDataFromStateData(data.StateData);
            var signer=provider==IntPtr.Zero?IntPtr.Zero:WTHelperGetProvSignerFromChain(provider,0,false,0);
            var cert=signer==IntPtr.Zero?IntPtr.Zero:WTHelperGetProvCertFromChain(signer,0);
            if(cert==IntPtr.Zero)throw new InvalidDataException("A verified signer is required.");
            using var certificate=new X509Certificate2(Marshal.PtrToStructure<ProviderCert>(cert).Certificate);
            string publisher=certificate.GetNameInfo(X509NameType.SimpleName,false);
            // Microsoft's .NET apphost certificate uses a product CN. Match
            // its organization by the X.500 OID, never by a subject substring.
            if(publisher==".NET" && !certificate.SubjectName.EnumerateRelativeDistinguishedNames().Any(r=>
                !r.HasMultipleElements && r.GetSingleElementType().Value=="2.5.4.10" &&
                r.GetSingleElementValue()=="Microsoft Corporation"))
                throw new InvalidDataException("This .NET publisher could not be tied to Microsoft.");
            if(!publishers.Contains(publisher,StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("The verified publisher does not match the selected product.");
        }
        finally
        {
            if(data.StateData!=IntPtr.Zero){data.State=2;WinVerifyTrust(new IntPtr(-1),ref action,ref data);}
            Marshal.FreeCoTaskMem(data.File);Marshal.FreeCoTaskMem(file.Path);
        }
    }
}
