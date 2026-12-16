// Release-only verifier. Inspects the two COG assemblies without loading their code.
// Format and compression come from the .NET SDK's HostModel Bundle v6 manifest.
using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Text;

public static class CogBinaryPrivacy
{
    static void CheckAssembly(byte[] bytes, string name)
    {
        using var image = new PEReader(new MemoryStream(bytes, writable: false));
        if (!image.HasMetadata || image.ReadDebugDirectory().Any(d => d.Type != DebugDirectoryEntryType.Reproducible))
            throw new InvalidDataException("Unexpected debug data in " + name + ". Rebuild without symbols.");
    }

    static void Scan(byte[] bytes, string name, byte[][] markers)
    {
        if (markers.Any(marker => bytes.AsSpan().IndexOf(marker) >= 0))
            throw new InvalidDataException("Private build path or machine marker in " + name + ".");
    }

    public static void Check(string payload, string single, long header, string[] paths)
    {
        var markers = paths.Where(p => !String.IsNullOrEmpty(p))
            .SelectMany(p => new[] {p, p.Replace('\\','/'), p.Replace("\\","\\\\")})
            .SelectMany(p => new[] {p, p.ToLowerInvariant(), p.ToUpperInvariant()}).Distinct()
            .SelectMany(p => new[] {Encoding.UTF8.GetBytes(p), Encoding.Unicode.GetBytes(p)}).ToArray();
        foreach (var path in Directory.EnumerateFiles(payload,"*",SearchOption.AllDirectories))
        {
            var bytes = File.ReadAllBytes(path);
            var name = Path.GetFileName(path);
            if (name == "COG.dll" || name == "COG.Core.dll") CheckAssembly(bytes,name);
            Scan(bytes,name,markers);
        }
        Scan(File.ReadAllBytes(single),Path.GetFileName(single),markers);

        // Read only this build's local EXE. No entry is written to disk or executed.
        using var source = File.OpenRead(single);
        using var reader = new BinaryReader(source);
        if (header <= 0 || header >= source.Length) throw new InvalidDataException("Unexpected bundle position.");
        source.Position = header;
        if (reader.ReadUInt32() != 6 || reader.ReadUInt32() != 0)
            throw new InvalidDataException("Review the SDK bundle format before shipping.");
        int count = reader.ReadInt32();
        if (count < 2 || count > 10000) throw new InvalidDataException("Unexpected bundle file count.");
        reader.ReadString(); // Bundle ID
        source.Position += 5 * sizeof(long); // deps, runtime config, flags
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int checkedAssemblies = 0;
        for (int i=0; i<count; i++)
        {
            long start = reader.ReadInt64(), original = reader.ReadInt64(), compressed = reader.ReadInt64();
            int type = reader.ReadByte();
            string name = reader.ReadString();
            if (!seen.Add(name) || name.EndsWith(".pdb",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Duplicate entry or debug symbols in bundle.");
            if (name != "COG.dll" && name != "COG.Core.dll") continue;
            const int limit = 16 * 1024 * 1024;
            if (type != 1 || start < 0 || compressed < 0 || compressed > limit || original <= 0 || original > limit ||
                start > header - (compressed > 0 ? compressed : original))
                throw new InvalidDataException("Unexpected COG entry in bundle.");
            long next = source.Position;
            source.Position = start;
            var bytes = new byte[(int)original];
            if (compressed > 0)
            {
                using var input = new MemoryStream(reader.ReadBytes((int)compressed),writable:false);
                using var zip = new DeflateStream(input, CompressionMode.Decompress);
                zip.ReadExactly(bytes);
                if (zip.ReadByte() != -1) throw new InvalidDataException("Bundle entry length mismatch.");
            }
            else source.ReadExactly(bytes);
            source.Position = next;
            CheckAssembly(bytes,name);
            checkedAssemblies++;
            Scan(bytes,name,markers);
            // The GUI embeds runtime notices in the single EXE only. Core must be identical.
            if (name == "COG.Core.dll" && !bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(payload,name))))
                throw new InvalidDataException("Single-file and directory core assemblies differ.");
        }
        if (checkedAssemblies != 2)
            throw new InvalidDataException("Missing COG bundle entry.");
    }
}
