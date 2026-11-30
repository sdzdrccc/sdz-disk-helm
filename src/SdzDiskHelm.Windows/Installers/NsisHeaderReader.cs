using System.IO.Compression;
using SharpCompress.Compressors.BZip2;
using SharpCompress.Compressors.LZMA;

namespace SdzDiskHelm.Windows.Installers;

/// <summary>NSIS 头里的页面表信息。</summary>
public sealed record NsisHeaderInfo
{
    public bool Found { get; init; }
    public bool HasDirectoryPage { get; init; }
    public bool HasCustomPage { get; init; }
    public int PageCount { get; init; }
    public string Error { get; init; } = "";
}

/// <summary>已解压的 NSIS 头与块表位置。</summary>
internal sealed class NsisArchive
{
    public byte[] Header { get; init; } = Array.Empty<byte>();
    public long DataBlockStart { get; init; }
    public bool Unicode { get; init; }
    public int PagesOffset { get; init; }
    public int PageCount { get; init; }
    public int EntriesOffset { get; init; }
    public int EntryCount { get; init; }
    public int StringsOffset { get; init; }
}

/// <summary>
/// 读取 NSIS 安装器的页面表：定位 firstheader，解压 header 块（deflate/zlib/bzip2/lzma），
/// 再读 pages 块判断有没有标准目录页（PWP_DIR）或自定义页（PWP_CUSTOM）。
/// 只读文件、不执行安装包；解析失败时由调用方回退。
/// </summary>
public static class NsisHeaderReader
{
    // FH_SIG + "NullsoftInst"
    private static readonly byte[] Signature =
    {
        0xEF, 0xBE, 0xAD, 0xDE,
        (byte)'N', (byte)'u', (byte)'l', (byte)'l',
        (byte)'s', (byte)'o', (byte)'f', (byte)'t',
        (byte)'I', (byte)'n', (byte)'s', (byte)'t',
    };

    // PWP_* enum values used by the NSIS page table.
    private const int PwpDir = 2;
    private const int PwpCustom = 6;

    public static NsisHeaderInfo Read(string path)
    {
        if (!TryOpen(path, out var archive, out var error))
        {
            return new NsisHeaderInfo { Error = error };
        }

        return ParsePages(archive);
    }

    /// <summary>只判断有没有 NSIS firstheader 签名（不要求头可解析）。</summary>
    public static bool HasSignature(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return TryLocate(stream, out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static bool TryOpen(string path, out NsisArchive archive, out string error)
    {
        archive = new NsisArchive();
        error = "";
        try
        {
            using var stream = File.OpenRead(path);
            if (!TryLocate(stream, out var position))
            {
                error = "没有找到 NSIS 头";
                return false;
            }

            var firstHeader = position - 4;
            if (firstHeader < 0 || firstHeader + 28 > stream.Length)
            {
                error = "NSIS 头不完整";
                return false;
            }

            stream.Seek(firstHeader, SeekOrigin.Begin);
            var first = new byte[28];
            stream.ReadExactly(first);

            var flags = ReadInt32(first, 0);
            if ((flags & ~0xF) != 0)
            {
                error = $"NSIS 头标志异常（0x{flags:X}），可能是加壳或定制安装器";
                return false;
            }

            var headerLength = ReadInt32(first, 20);
            if (headerLength <= 0 || headerLength > 64 * 1024 * 1024)
            {
                error = "NSIS 头长度异常";
                return false;
            }

            var lengthAll = ReadInt32(first, 24);
            if (lengthAll <= 0 || firstHeader + 28L + lengthAll > stream.Length)
            {
                error = "NSIS 数据长度异常";
                return false;
            }

            stream.Seek(firstHeader + 28, SeekOrigin.Begin);
            var lengthBytes = new byte[4];
            stream.ReadExactly(lengthBytes);
            var inputLength = ReadInt32(lengthBytes, 0);
            var compressed = (inputLength & unchecked((int)0x80000000)) != 0;
            inputLength &= 0x7FFFFFFF;
            if (inputLength <= 0 || inputLength > 64 * 1024 * 1024
                || firstHeader + 32L + inputLength > stream.Length)
            {
                error = "NSIS 压缩块长度异常";
                return false;
            }

            var payload = new byte[inputLength];
            stream.ReadExactly(payload);

            byte[] data;
            if (!compressed)
            {
                data = payload;
                if (data.Length != headerLength)
                {
                    error = "NSIS 头长度不匹配";
                    return false;
                }
            }
            else if (!TryDecompress(payload, headerLength, out data))
            {
                error = "NSIS 头解压失败";
                return false;
            }

            var pagesOffset = ReadInt32(data, 4);
            var pageCount = ReadInt32(data, 8);
            var entriesOffset = ReadInt32(data, 4 + 2 * 8);
            var entryCount = ReadInt32(data, 4 + 2 * 8 + 4);
            var stringsOffset = ReadInt32(data, 4 + 3 * 8);

            archive = new NsisArchive
            {
                Header = data,
                DataBlockStart = firstHeader + 32L + inputLength,
                Unicode = LooksUnicode(data, stringsOffset),
                PagesOffset = pagesOffset,
                PageCount = pageCount,
                EntriesOffset = entriesOffset,
                EntryCount = entryCount,
                StringsOffset = stringsOffset,
            };
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or InvalidDataException or OverflowException or NotSupportedException)
        {
            error = "NSIS 头解析失败：" + ex.Message;
            return false;
        }
    }

    private static NsisHeaderInfo ParsePages(NsisArchive archive)
    {
        var data = archive.Header;
        if (archive.PagesOffset <= 0 || archive.PageCount <= 0 || archive.PageCount > 64
            || archive.PagesOffset + archive.PageCount * 64 > data.Length)
        {
            return new NsisHeaderInfo { Error = "NSIS 页面表偏移异常" };
        }

        var hasDirectory = false;
        var hasCustom = false;
        for (var i = 0; i < archive.PageCount; i++)
        {
            var wndprocId = ReadInt32(data, archive.PagesOffset + i * 64 + 4);
            if (wndprocId == PwpDir)
            {
                hasDirectory = true;
            }
            else if (wndprocId == PwpCustom)
            {
                hasCustom = true;
            }
        }

        return new NsisHeaderInfo
        {
            Found = true,
            HasDirectoryPage = hasDirectory,
            HasCustomPage = hasCustom,
            PageCount = archive.PageCount,
        };
    }

    private static bool LooksUnicode(byte[] data, int stringsOffset)
    {
        if (stringsOffset <= 0 || stringsOffset + 8 > data.Length)
        {
            return false;
        }

        // 典型开头是空串：Unicode 为 00 00 50 00（"P"），ANSI 为 00 50 ...
        return data[stringsOffset] == 0 && data[stringsOffset + 1] == 0
               && data[stringsOffset + 2] != 0 && data[stringsOffset + 3] == 0;
    }

    internal static bool TryDecompress(byte[] payload, int expected, out byte[] data)
    {
        if (TryOnce(payload, p => new DeflateStream(new MemoryStream(p), CompressionMode.Decompress), expected, out data))
        {
            return true;
        }

        if (TryOnce(payload, p => new ZLibStream(new MemoryStream(p), CompressionMode.Decompress), expected, out data))
        {
            return true;
        }

        if (TryOnce(payload,
                p => BZip2Stream.Create(new MemoryStream(p), SharpCompress.Compressors.CompressionMode.Decompress, false, false, false),
                expected,
                out data))
        {
            return true;
        }

        if (TryLzma(payload, expected, out data))
        {
            return true;
        }

        data = Array.Empty<byte>();
        return false;
    }

    internal static bool TryDecompressUnknown(byte[] payload, out byte[] data)
    {
        const int maxSize = 32 * 1024 * 1024;
        var buffer = new MemoryStream();
        if (TryCopy(payload, p => new DeflateStream(new MemoryStream(p), CompressionMode.Decompress), maxSize, buffer)
            || TryCopy(payload, p => new ZLibStream(new MemoryStream(p), CompressionMode.Decompress), maxSize, buffer)
            || TryCopy(payload,
                p => BZip2Stream.Create(new MemoryStream(p), SharpCompress.Compressors.CompressionMode.Decompress, false, false, false),
                maxSize,
                buffer)
            || TryLzmaCopy(payload, maxSize, buffer))
        {
            data = buffer.ToArray();
            return true;
        }

        data = Array.Empty<byte>();
        return false;
    }

    private static bool TryOnce(byte[] payload, Func<byte[], Stream> factory, int expected, out byte[] data)
    {
        try
        {
            using var decoder = factory(payload);
            using var output = new MemoryStream();
            decoder.CopyTo(output);
            if (output.Length == expected)
            {
                data = output.ToArray();
                return true;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // 尝试下一种压缩方式。
        }

        data = Array.Empty<byte>();
        return false;
    }

    private static bool TryCopy(byte[] payload, Func<byte[], Stream> factory, int maxSize, MemoryStream output)
    {
        output.SetLength(0);
        try
        {
            using var decoder = factory(payload);
            CopyLimited(decoder, output, maxSize);
            return output.Length > 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static bool TryLzma(byte[] payload, int expected, out byte[] data)
    {
        data = Array.Empty<byte>();
        if (payload.Length <= 5)
        {
            return false;
        }

        try
        {
            var properties = payload[..5];
            using var input = new MemoryStream(payload, 5, payload.Length - 5);
            using var decoder = LzmaStream.Create(properties, input, payload.Length - 5, expected, false);
            using var output = new MemoryStream();
            decoder.CopyTo(output);
            if (output.Length == expected)
            {
                data = output.ToArray();
                return true;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // 不是 LZMA 或长度不符。
        }

        return false;
    }

    private static bool TryLzmaCopy(byte[] payload, int maxSize, MemoryStream output)
    {
        output.SetLength(0);
        if (payload.Length <= 5)
        {
            return false;
        }

        try
        {
            var properties = payload[..5];
            using var input = new MemoryStream(payload, 5, payload.Length - 5);
            using var decoder = LzmaStream.Create(properties, input, payload.Length - 5, -1, false);
            CopyLimited(decoder, output, maxSize);
            return output.Length > 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static void CopyLimited(Stream source, MemoryStream target, int maxSize)
    {
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            target.Write(buffer, 0, read);
            if (target.Length > maxSize)
            {
                throw new InvalidDataException("解压数据过大");
            }
        }
    }

    private static bool TryLocate(Stream stream, out long position)
    {
        position = -1;
        const int chunkSize = 1 << 20;
        var overlap = Signature.Length + 32;
        var buffer = new byte[chunkSize + overlap];
        var carry = 0;
        long baseOffset = 0;

        while (true)
        {
            var read = stream.Read(buffer, carry, chunkSize);
            if (read <= 0)
            {
                return false;
            }

            var total = carry + read;
            for (var i = 0; i <= total - Signature.Length; i++)
            {
                var match = true;
                for (var j = 0; j < Signature.Length; j++)
                {
                    if (buffer[i + j] != Signature[j])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    position = baseOffset + i;
                    return true;
                }
            }

            var keep = Math.Min(total, overlap);
            Array.Copy(buffer, total - keep, buffer, 0, keep);
            baseOffset += total - keep;
            carry = keep;
        }
    }

    internal static int ReadInt32(byte[] buffer, int offset) =>
        buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16) | (buffer[offset + 3] << 24);
}
