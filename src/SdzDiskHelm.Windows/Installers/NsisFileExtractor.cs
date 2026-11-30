using System.Text;
using System.Text.RegularExpressions;

namespace SdzDiskHelm.Windows.Installers;

/// <summary>NSIS 包内 XML 界面的检查结果。</summary>
public sealed record NsisXmlFinding
{
    public bool Found { get; init; }
    public bool HasPathPicker { get; init; }
    public string FileName { get; init; } = "";
    public string Evidence { get; init; } = "";
    public string Error { get; init; } = "";
}

/// <summary>
/// 从 NSIS 安装器里取出自定义界面 XML，检查有没有“安装路径”输入框/更改按钮。
/// 只解压包内的 XML 文件，不写盘、不执行安装包。
/// </summary>
public static class NsisFileExtractor
{
    // EW_EXTRACTFILE in the NSIS 3 Unicode layout.
    private const int ExtractFileOpcode = 20;
    private const int MaxXmlFiles = 16;
    private const int MaxXmlSize = 4 * 1024 * 1024;

    public static NsisXmlFinding FindPathPickerXml(string path)
    {
        if (!NsisHeaderReader.TryOpen(path, out var archive, out var error))
        {
            return new NsisXmlFinding { Error = error };
        }

        try
        {
            var header = archive.Header;
            var entries = archive.EntriesOffset;
            var count = archive.EntryCount;
            if (entries <= 0 || count <= 0 || entries + count * 28L > header.Length)
            {
                return new NsisXmlFinding { Error = "NSIS 入口表异常" };
            }

            using var stream = File.OpenRead(path);
            NsisXmlFinding? firstXml = null;
            var extracted = 0;

            for (var i = 0; i < count && extracted < MaxXmlFiles; i++)
            {
                var entry = entries + i * 28;
                if (NsisHeaderReader.ReadInt32(header, entry) != ExtractFileOpcode)
                {
                    continue;
                }

                var nameIndex = NsisHeaderReader.ReadInt32(header, entry + 8);
                if (nameIndex < 0)
                {
                    continue;
                }

                var fileName = ReadString(header, archive.StringsOffset, nameIndex, archive.Unicode);
                if (fileName.Length == 0
                    || !fileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var dataOffset = (uint)NsisHeaderReader.ReadInt32(header, entry + 12);
                var bytes = ExtractFile(stream, archive.DataBlockStart, dataOffset, MaxXmlSize);
                if (bytes is null)
                {
                    continue;
                }

                extracted++;
                var text = DecodeXml(bytes);
                var (hasPicker, evidence) = DetectPathPicker(text);
                var finding = new NsisXmlFinding
                {
                    Found = true,
                    HasPathPicker = hasPicker,
                    FileName = fileName,
                    Evidence = evidence,
                };

                if (hasPicker)
                {
                    return finding;
                }

                firstXml ??= finding;
            }

            return firstXml ?? new NsisXmlFinding { Error = "包内没有找到 XML 界面文件" };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or InvalidDataException or OverflowException or NotSupportedException)
        {
            return new NsisXmlFinding { Error = "XML 提取失败：" + ex.Message };
        }
    }

    /// <summary>扫描 NSIS 头字符串表里的路径界面文案（无 XML 的自绘皮肤会用）。</summary>
    public static (bool Found, string Evidence) FindPathLabelsInHeader(string path)
    {
        if (!NsisHeaderReader.TryOpen(path, out var archive, out _))
        {
            return (false, "");
        }

        var unicode = Encoding.Unicode.GetString(archive.Header);
        var uni = DetectPathLabels(unicode);
        if (uni.Found)
        {
            return uni;
        }

        var ansi = Encoding.Latin1.GetString(archive.Header);
        return DetectPathLabels(ansi);
    }

    /// <summary>只匹配路径界面文案，避免把普通结构名误当控件（公开以便单测）。</summary>
    public static (bool Found, string Evidence) DetectPathLabels(string text)
    {
        if (text.Contains("安装路径", StringComparison.Ordinal)
            || text.Contains("安装位置", StringComparison.Ordinal)
            || text.Contains("选择安装目录", StringComparison.Ordinal)
            || text.Contains("选择目录", StringComparison.Ordinal)
            || text.Contains("选择文件夹", StringComparison.Ordinal))
        {
            return (true, "安装路径文案");
        }

        if (text.Contains("Install Location", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Destination Folder", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Browse...", StringComparison.OrdinalIgnoreCase))
        {
            return (true, "英文路径文案");
        }

        return (false, "");
    }

    /// <summary>检查一段 XML 里有没有路径输入/更改位置控件（公开以便单测）。</summary>
    public static (bool HasPicker, string Evidence) DetectPathPicker(string xml)
    {
        if (xml.Contains("安装路径", StringComparison.Ordinal)
            || xml.Contains("安装位置", StringComparison.Ordinal)
            || xml.Contains("选择文件夹", StringComparison.Ordinal)
            || xml.Contains("选择目录", StringComparison.Ordinal))
        {
            return (true, "中文“安装路径/安装位置”文案");
        }

        if (xml.Contains("Install Location", StringComparison.OrdinalIgnoreCase)
            || xml.Contains("Destination Folder", StringComparison.OrdinalIgnoreCase)
            || xml.Contains("Browse...", StringComparison.OrdinalIgnoreCase))
        {
            return (true, "英文路径选择文案");
        }

        if (Regex.IsMatch(xml,
                @"name\s*=\s*""[^""]*(?:install|setup|edit|custom|dir)[_-]?path[^""]*""",
                RegexOptions.IgnoreCase))
        {
            return (true, "路径控件名");
        }

        if (Regex.IsMatch(xml, @"<\s*(?:RichEdit|Edit)\b[^>]*name\s*=\s*""[^""]*path[^""]*""",
                RegexOptions.IgnoreCase))
        {
            return (true, "路径输入框");
        }

        return (false, "");
    }

    private static byte[]? ExtractFile(Stream stream, long dataBlockStart, long offset, int maxSize)
    {
        var position = dataBlockStart + offset;
        if (position < 0 || position + 4 > stream.Length)
        {
            return null;
        }

        stream.Seek(position, SeekOrigin.Begin);
        var lengthBytes = new byte[4];
        stream.ReadExactly(lengthBytes);
        var inputLength = NsisHeaderReader.ReadInt32(lengthBytes, 0);
        var compressed = (inputLength & unchecked((int)0x80000000)) != 0;
        inputLength &= 0x7FFFFFFF;
        if (inputLength <= 0 || inputLength > 16 * 1024 * 1024
            || position + 4L + inputLength > stream.Length)
        {
            return null;
        }

        var payload = new byte[inputLength];
        stream.ReadExactly(payload);

        if (!compressed)
        {
            return payload.Length <= maxSize ? payload : null;
        }

        return NsisHeaderReader.TryDecompressUnknown(payload, out var data) && data.Length <= maxSize
            ? data
            : null;
    }

    private static string ReadString(byte[] data, int stringsOffset, int index, bool unicode)
    {
        var position = stringsOffset + index * (unicode ? 2 : 1);
        if (position < 0 || position >= data.Length)
        {
            return "";
        }

        if (unicode)
        {
            var end = position;
            while (end + 1 < data.Length && !(data[end] == 0 && data[end + 1] == 0))
            {
                end += 2;
            }

            var length = end - position;
            return length <= 0 ? "" : Encoding.Unicode.GetString(data, position, length);
        }
        else
        {
            var end = position;
            while (end < data.Length && data[end] != 0)
            {
                end++;
            }

            return end <= position ? "" : Encoding.Latin1.GetString(data, position, end - position);
        }
    }

    private static string DecodeXml(byte[] bytes)
    {
        var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        return Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset).Replace("\0", "");
    }
}
