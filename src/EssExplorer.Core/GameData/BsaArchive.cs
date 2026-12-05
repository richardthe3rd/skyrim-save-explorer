using System.Globalization;
using System.IO.Compression;
using System.Text;
using EssExplorer.Core.Decoding;

namespace EssExplorer.Core.GameData;

/// <summary>
/// A BSA archive, versions 104 (Skyrim) and 105 (Skyrim SE), per UESP's Archive File Format page:
/// <list type="bullet">
/// <item>Header (36 bytes): "BSA\0", version, folder records offset (36), archive flags, folder count,
/// file count, total folder name length, total file name length, file flags (uint16), padding.</item>
/// <item>Folder records: name hash (8), file count (4), [v105: 4 padding], offset (4), [v105: 4 padding].</item>
/// <item>File record blocks, one per folder: the folder name as a bzstring (flag 0x1), then that
/// folder's file records: name hash (8), size (4; bit 0x40000000 flips the archive's default
/// compression), offset from the start of the archive (4).</item>
/// <item>File names (flag 0x2): one zero-terminated name per file, in record order.</item>
/// <item>File data: a bstring with the full path first when flag 0x100 is set; compressed data is a
/// uint32 original size then zlib (v104) or an LZ4 frame (v105).</item>
/// </list>
/// Only the directory is read when opening; files are read on demand. Untrusted input: malformed
/// archives are a <see cref="DecodeException"/>.
/// </summary>
public sealed class BsaArchive : IDataFiles
{
    private const uint DirectoryNames = 0x1;
    private const uint FileNames = 0x2;
    private const uint CompressedByDefault = 0x4;
    private const uint Xbox360 = 0x40;
    private const uint EmbeddedNames = 0x100;
    private const uint FlipCompression = 0x40000000;
    private const uint SizeMask = 0x3FFFFFFF;
    private const int MaxFileSize = 256 << 20;

    private readonly Func<Stream?> open;
    private readonly Dictionary<string, (uint Offset, uint Size, bool Compressed)> files;
    private readonly uint version;
    private readonly uint flags;

    private BsaArchive(Func<Stream?> open, uint version, uint flags, Dictionary<string, (uint, uint, bool)> files)
    {
        this.open = open;
        this.version = version;
        this.flags = flags;
        this.files = files;
    }

    /// <summary>The files in the archive, as lower-case paths with backslashes.</summary>
    public IEnumerable<string> Paths => files.Keys;

    /// <summary>Read an archive's directory. <paramref name="open"/> is called again for each file read.</summary>
    public static BsaArchive Read(Func<Stream?> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        using var stream = open() ?? throw new DecodeException("archive could not be opened");
        var head = ReadBytes(stream, 36);
        var h = new Reader(head, context: "BSA header");
        if (h.UInt32() != 0x00415342)
        {
            throw h.Fail("not a BSA archive");
        }

        var version = h.UInt32();
        if (version is not (104 or 105))
        {
            throw h.Fail(string.Create(CultureInfo.InvariantCulture, $"BSA version {version} is not supported (104 or 105)"));
        }

        var offset = h.UInt32();
        var flags = h.UInt32();
        if ((flags & Xbox360) != 0)
        {
            throw h.Fail("Xbox 360 (big-endian) archives are not supported");
        }

        var folderCount = h.UInt32();
        var fileCount = h.UInt32();
        var folderNamesLength = h.UInt32();
        var fileNamesLength = h.UInt32();
        if (offset != 36)
        {
            throw h.Fail(string.Create(CultureInfo.InvariantCulture, $"folder records at {offset}, not 36"));
        }

        long folderRecordSize = version == 105 ? 24 : 16;
        var folderNames = (flags & DirectoryNames) != 0 ? folderCount + (long)folderNamesLength : 0; // length bytes + names
        var directorySize = (folderCount * folderRecordSize) + folderNames + (fileCount * 16L) + fileNamesLength;
        if (directorySize > MaxFileSize || (stream.CanSeek && directorySize > stream.Length - 36))
        {
            throw h.Fail("the directory is larger than the archive");
        }

        var r = new Reader(ReadBytes(stream, (int)directorySize), @base: 36, context: "BSA directory");
        var counts = new List<uint>();
        for (var i = 0; i < folderCount; i++)
        {
            r.UInt64(); // name hash
            counts.Add(r.UInt32());
            if (version == 105)
            {
                r.UInt32();
                r.UInt32();
                r.UInt32();
            }
            else
            {
                r.UInt32();
            }
        }

        var records = new List<(string Folder, uint Size, uint Offset)>();
        foreach (var count in counts)
        {
            var folder = "";
            if ((flags & DirectoryNames) != 0)
            {
                var length = r.UInt8(); // bzstring: the length counts the terminating zero
                folder = PluginFile.ZString(r.Bytes(length));
            }

            r.Count(count, 16, "file records");
            for (var i = 0; i < count; i++)
            {
                r.UInt64(); // name hash
                var size = r.UInt32();
                records.Add((folder, size, r.UInt32()));
            }
        }

        if (records.Count != fileCount)
        {
            throw r.Fail(string.Create(CultureInfo.InvariantCulture, $"{records.Count} file records, header says {fileCount}"));
        }

        if ((flags & FileNames) == 0)
        {
            throw r.Fail("archive without file names cannot be searched by name");
        }

        var names = r.Bytes(fileNamesLength);
        var result = new Dictionary<string, (uint, uint, bool)>(records.Count, StringComparer.OrdinalIgnoreCase);
        var start = 0;
        foreach (var (folder, size, at) in records)
        {
            var end = Array.IndexOf(names, (byte)0, start);
            if (end < 0)
            {
                throw r.Fail("file names end early");
            }

            var name = Encoding.Latin1.GetString(names, start, end - start);
            start = end + 1;
            var compressed = ((flags & CompressedByDefault) != 0) != ((size & FlipCompression) != 0);
            result[folder.Length == 0 ? name : $@"{folder}\{name}"] = (at, size & SizeMask, compressed);
        }

        return new BsaArchive(open, version, flags, result);
    }

    public Stream? Open(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        return files.TryGetValue(relativePath.Replace('/', '\\'), out var file) ? new MemoryStream(ReadFile(file), writable: false) : null;
    }

    private byte[] ReadFile((uint Offset, uint Size, bool Compressed) file)
    {
        using var stream = open() ?? throw new DecodeException("archive could not be opened");
        if (file.Size > MaxFileSize || (stream.CanSeek && file.Offset + (long)file.Size > stream.Length))
        {
            throw new DecodeException(string.Create(CultureInfo.InvariantCulture, $"archive file at 0x{file.Offset:X} runs past the archive"));
        }

        if (stream.CanSeek)
        {
            stream.Seek(file.Offset, SeekOrigin.Begin);
        }
        else
        {
            ReadBytes(stream, (int)file.Offset);
        }

        var data = ReadBytes(stream, (int)file.Size);
        var r = new Reader(data, @base: file.Offset, context: "archive file");
        if ((flags & EmbeddedNames) != 0)
        {
            r.Bytes(r.UInt8()); // bstring: the file's full path
        }

        if (!file.Compressed)
        {
            return r.Bytes(r.Remaining);
        }

        var original = r.UInt32();
        if (original > MaxFileSize)
        {
            throw r.Fail(string.Create(CultureInfo.InvariantCulture, $"compressed file claims {original} bytes"));
        }

        var packed = r.Bytes(r.Remaining);
        if (version == 105)
        {
            return Lz4Frame.Decompress(packed, (int)original);
        }

        try
        {
            var output = new byte[original];
            using var zlib = new ZLibStream(new MemoryStream(packed), CompressionMode.Decompress);
            zlib.ReadExactly(output);
            return output;
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
        {
            throw new DecodeException($"archive file could not be decompressed: {e.Message}", e);
        }
    }

    private static byte[] ReadBytes(Stream stream, int count)
    {
        var buffer = new byte[count];
        if (stream.ReadAtLeast(buffer, count, throwOnEndOfStream: false) != count)
        {
            throw new DecodeException("archive ends early");
        }

        return buffer;
    }
}

/// <summary>The Data folder as the game sees it: loose files first, then the archives that hold them.</summary>
public static class GameDataFiles
{
    /// <summary>
    /// Loose files, then each plugin's own archive (<c>&lt;plugin&gt;.bsa</c>, later plugins first), then
    /// <c>Skyrim - Patch.bsa</c> and <c>Skyrim - Interface.bsa</c>, which hold Skyrim SE's STRINGS (the
    /// patch archive has the newer copies). An archive that is missing or unreadable is left out.
    /// </summary>
    public static IDataFiles WithArchives(IDataFiles loose, IEnumerable<string> plugins)
    {
        ArgumentNullException.ThrowIfNull(loose);
        ArgumentNullException.ThrowIfNull(plugins);
        var archives = plugins.Reverse().Select(p => Path.GetFileNameWithoutExtension(p) + ".bsa")
            .Concat(["Skyrim - Patch.bsa", "Skyrim - Interface.bsa"])
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var sources = new List<IDataFiles> { loose };
        foreach (var name in archives)
        {
            try
            {
                using (var probe = loose.Open(name))
                {
                    if (probe is null)
                    {
                        continue;
                    }
                }

                sources.Add(BsaArchive.Read(() => loose.Open(name)));
            }
            catch (Exception e) when (e is DecodeException or IOException or UnauthorizedAccessException)
            {
                // An unreadable archive only hides what it holds; the rest still works.
            }
        }

        return new LayeredDataFiles([.. sources]);
    }
}

/// <summary>
/// Several sources of Data files, the first that has a file wins: loose files, then archives. The
/// game also lets loose files override archives. A source whose copy cannot be read (a damaged entry in
/// an archive, a locked loose file) is passed over for the next one; if no source can give the file,
/// the first error is thrown.
/// </summary>
public sealed class LayeredDataFiles(params IDataFiles[] sources) : IDataFiles
{
    public Stream? Open(string relativePath)
    {
        Exception? error = null;
        foreach (var source in sources)
        {
            try
            {
                if (source.Open(relativePath) is { } stream)
                {
                    return stream;
                }
            }
            catch (Exception e) when (e is DecodeException or IOException or UnauthorizedAccessException)
            {
                error ??= e;
            }
        }

        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
        }

        return null;
    }
}
