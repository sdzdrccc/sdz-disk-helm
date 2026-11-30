using System.Text;
using System.Text.RegularExpressions;
using SharpCompress.Compressors.LZMA;

namespace SdzDiskHelm.Windows.Installers;

/// <summary>Inno 脚本里的 DisableDirPage 取值。</summary>
public enum InnoDirPage
{
    Unknown = 0,
    /// <summary>默认：首次安装显示目录页，检测到旧安装时隐藏。</summary>
    Auto = 1,
    No = 2,
    Yes = 3,
}

/// <summary>Inno setup header 里与本问题相关的字段。</summary>
public sealed record InnoHeaderInfo
{
    public bool Found { get; init; }
    public string Version { get; init; } = "";
    public string AppName { get; init; } = "";
    public string DefaultDirName { get; init; } = "";
    public InnoDirPage DisableDirPage { get; init; } = InnoDirPage.Unknown;
    public string Error { get; init; } = "";
}

/// <summary>
/// 解析 Inno Setup 的 setup header（LZMA1 压缩 + 4KiB 分块 CRC），只读文件、不执行安装包。
/// 只覆盖 5.2+ / 6.x 的 32 位数据格式；解析失败时由调用方回退到框架默认判断。
/// </summary>
public static class InnoHeaderReader
{
    public static InnoHeaderInfo Read(string path)
    {
        try
        {
            if (!InnoHeaderProbe.TryLocate(path, out var location))
            {
                return new InnoHeaderInfo { Error = "没有找到 Inno 数据块" };
            }

            var version = ParseVersion(location.Version);
            if (version is null)
            {
                return new InnoHeaderInfo { Version = location.Version, Error = "无法解析 Inno 版本号" };
            }

            var (code, unicode) = version.Value;
            if (code < 5_020_000)
            {
                return new InnoHeaderInfo { Version = location.Version, Error = "Inno 版本过旧，暂不支持" };
            }

            var data = Decompress(path, location);
            return ParseHeader(data, code, unicode, location.Version);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or IndexOutOfRangeException
                                       or OverflowException or FormatException or ArgumentException
                                       or NotSupportedException)
        {
            return new InnoHeaderInfo { Error = "头解析失败：" + ex.Message };
        }
    }

    private static (int Code, bool Unicode)? ParseVersion(string version)
    {
        var match = Regex.Match(version, @"\((\d+)\.(\d+)\.(\d+)(?:\.(\d+))?\)");
        if (!match.Success)
        {
            return null;
        }

        var a = int.Parse(match.Groups[1].Value);
        var b = int.Parse(match.Groups[2].Value);
        var c = int.Parse(match.Groups[3].Value);
        var d = match.Groups[4].Success ? int.Parse(match.Groups[4].Value) : 0;
        var code = a * 1_000_000 + b * 10_000 + c * 100 + d;
        var unicode = version.Contains("(u)", StringComparison.OrdinalIgnoreCase) || code >= 6_030_000;
        return (code, unicode);
    }

    private static byte[] Decompress(string path, InnoHeaderLocation location)
    {
        using var stream = File.OpenRead(path);
        stream.Seek(location.Offset + 73, SeekOrigin.Begin);
        var stored = new byte[location.StoredSize];
        stream.ReadExactly(stored);

        var raw = new MemoryStream(location.StoredSize);
        var position = 0;
        while (position < stored.Length)
        {
            if (position + 4 > stored.Length)
            {
                throw new InvalidDataException("分块头不完整");
            }

            var expected = BitConverter.ToUInt32(stored, position);
            var length = Math.Min(4096, stored.Length - position - 4);
            if (InnoHeaderProbe.Crc32(stored, position + 4, length) != expected)
            {
                throw new InvalidDataException("分块 CRC 不匹配");
            }

            raw.Write(stored, position + 4, length);
            position += 4 + length;
        }

        var rawBytes = raw.ToArray();
        if (!location.Compressed)
        {
            return rawBytes;
        }

        if (rawBytes.Length < 6)
        {
            throw new InvalidDataException("LZMA 数据过短");
        }

        var properties = rawBytes[..5];
        using var input = new MemoryStream(rawBytes, 5, rawBytes.Length - 5);
        using var decompressor = LzmaStream.Create(properties, input, rawBytes.Length - 5, -1, false);
        using var output = new MemoryStream();
        decompressor.CopyTo(output);
        return output.ToArray();
    }

    private static InnoHeaderInfo ParseHeader(byte[] data, int code, bool unicode, string versionText)
    {
        var reader = new Cursor(data);

        bool AtLeast(int a, int b, int c = 0, int d = 0) => code >= a * 1_000_000 + b * 10_000 + c * 100 + d;
        bool Below(int a, int b, int c = 0, int d = 0) => code < a * 1_000_000 + b * 10_000 + c * 100 + d;

        var appName = reader.ReadString(unicode);

        reader.SkipString(); // app_versioned_name
        reader.SkipString(); // app_id
        reader.SkipString(); // copyright
        reader.SkipString(); // publisher
        reader.SkipString(); // publisher_url
        if (AtLeast(5, 1, 13))
        {
            reader.SkipString(); // support phone
        }

        reader.SkipString(); // support_url
        reader.SkipString(); // updates_url
        reader.SkipString(); // app_version

        var defaultDir = reader.ReadString(unicode);

        reader.SkipString(); // default_group_name
        if (Below(3, 0, 0))
        {
            reader.SkipString();
        }

        reader.SkipString(); // base_filename

        if (AtLeast(1, 3, 0) && Below(5, 2, 5))
        {
            reader.SkipString();
            reader.SkipString();
            reader.SkipString();
        }

        reader.SkipString(); // uninstall_files_dir

        if (AtLeast(1, 3, 6))
        {
            reader.SkipString(); // uninstall_name
            reader.SkipString(); // uninstall_icon
        }

        if (AtLeast(1, 3, 14))
        {
            reader.SkipString(); // app_mutex
        }

        if (AtLeast(3, 0, 0))
        {
            reader.SkipString(); // default_user_name
            reader.SkipString(); // default_user_organisation
        }

        if (AtLeast(4, 0, 0))
        {
            reader.SkipString(); // default_serial
        }

        if (AtLeast(4, 0, 0) && Below(5, 2, 5))
        {
            reader.SkipString(); // compiled_code (old location)
        }

        if (AtLeast(4, 2, 4))
        {
            reader.SkipString(); // readme
            reader.SkipString(); // contact
            reader.SkipString(); // comments
            reader.SkipString(); // modify_path
        }

        if (AtLeast(5, 3, 8))
        {
            reader.SkipString(); // create_uninstall_registry_key
        }

        if (AtLeast(5, 3, 10))
        {
            reader.SkipString(); // uninstallable
        }

        if (AtLeast(5, 5, 0))
        {
            reader.SkipString(); // close_applications_filter
        }

        if (AtLeast(5, 5, 6))
        {
            reader.SkipString(); // setup_mutex
        }

        if (AtLeast(5, 6, 1))
        {
            reader.SkipString(); // changes_environment
            reader.SkipString(); // changes_associations
        }

        if (AtLeast(6, 3, 0))
        {
            reader.SkipString(); // architectures_allowed_expr
            reader.SkipString(); // architectures_installed_in_64bit_mode_expr
        }

        if (AtLeast(5, 2, 5))
        {
            reader.SkipString(); // license_text
            reader.SkipString(); // info_before
            reader.SkipString(); // info_after
        }

        if (AtLeast(5, 2, 1) && Below(5, 3, 10))
        {
            reader.SkipString(); // uninstaller_signature
        }

        if (AtLeast(5, 2, 5))
        {
            reader.SkipString(); // compiled_code
        }

        if (AtLeast(2, 0, 6) && !unicode)
        {
            reader.Skip(32); // lead bytes
        }

        reader.Skip(4); // language_count
        if (AtLeast(4, 2, 1))
        {
            reader.Skip(4); // message_count
        }

        if (AtLeast(4, 1, 0))
        {
            reader.Skip(4); // permission_count
        }

        if (AtLeast(2, 0, 0))
        {
            reader.Skip(4); // type_count
            reader.Skip(4); // component_count
            reader.Skip(4); // task_count
        }

        reader.Skip(40); // directory/file/data/icon/ini/registry/delete/uninstall_delete/run/uninstall_run counts

        // Windows version structs: two (build u16, minor u8, major u8) plus service pack.
        reader.Skip(8);
        if (AtLeast(1, 3, 19))
        {
            reader.Skip(2);
        }

        if (Below(6, 4, 0, 1))
        {
            reader.Skip(4); // back_color
        }

        if (AtLeast(1, 3, 3) && Below(6, 4, 0, 1))
        {
            reader.Skip(4); // back_color2
        }

        if (Below(5, 5, 7))
        {
            reader.Skip(4); // image_back_color
        }

        if (AtLeast(2, 0, 0) && Below(5, 0, 4))
        {
            reader.Skip(4); // small_image_back_color
        }

        if (AtLeast(6, 0, 0))
        {
            reader.Skip(1); // wizard style
            reader.Skip(8); // resize x/y
        }

        if (AtLeast(5, 5, 7))
        {
            reader.Skip(1); // image alpha format
        }

        if (AtLeast(6, 4, 0))
        {
            reader.Skip(32 + 44); // password sha256 + salt
        }
        else if (AtLeast(5, 3, 9))
        {
            reader.Skip(20); // sha1
            reader.Skip(8); // salt
        }
        else
        {
            reader.Skip(16); // md5
            reader.Skip(8); // salt
        }

        if (AtLeast(4, 0, 0))
        {
            reader.Skip(8); // extra disk space
            reader.Skip(4); // slices per disk
        }
        else
        {
            reader.Skip(8);
        }

        if (AtLeast(2, 0, 0) && Below(5, 0, 0))
        {
            reader.Skip(1); // install mode
        }

        reader.Skip(1); // uninstall log mode

        if (Below(5, 0, 0) && AtLeast(2, 0, 0))
        {
            reader.Skip(1); // uninstall style
        }

        reader.Skip(1); // dir exists warning

        if (AtLeast(5, 3, 7) || AtLeast(3, 0, 4))
        {
            reader.Skip(1); // privileges required
        }

        if (AtLeast(5, 7, 0))
        {
            reader.Skip(1); // privileges override flags
        }

        if (AtLeast(4, 0, 10))
        {
            reader.Skip(1); // show language dialog
            reader.Skip(1); // language detection
        }

        if (AtLeast(4, 1, 5))
        {
            reader.Skip(1); // compression
        }

        if (AtLeast(6, 3, 0))
        {
            // architectures are stored as expressions
        }
        else if (AtLeast(5, 1, 0))
        {
            reader.Skip(2);
        }

        if (AtLeast(5, 2, 1) && Below(5, 3, 10))
        {
            reader.Skip(8); // signed uninstaller size + checksum
        }

        InnoDirPage disabled;
        if (AtLeast(5, 3, 3))
        {
            disabled = reader.U8() switch
            {
                0 => InnoDirPage.Auto,
                1 => InnoDirPage.No,
                2 => InnoDirPage.Yes,
                _ => InnoDirPage.Unknown,
            };
        }
        else
        {
            var flags = reader.U8();
            disabled = (flags & 0b1000) != 0 ? InnoDirPage.Yes : InnoDirPage.No;
        }

        return new InnoHeaderInfo
        {
            Found = true,
            Version = versionText,
            AppName = appName,
            DefaultDirName = defaultDir,
            DisableDirPage = disabled,
        };
    }

    private sealed class Cursor
    {
        private readonly byte[] _data;
        private int _position;

        public Cursor(byte[] data) => _data = data;

        public byte U8()
        {
            Ensure(1);
            return _data[_position++];
        }

        public void Skip(int count)
        {
            Ensure(count);
            _position += count;
        }

        public void SkipString()
        {
            var length = checked((int)U32());
            Skip(length);
        }

        public string ReadString(bool unicode)
        {
            var length = checked((int)U32());
            Ensure(length);
            var text = unicode
                ? Encoding.Unicode.GetString(_data, _position, length)
                : Encoding.Latin1.GetString(_data, _position, length);
            _position += length;
            return text;
        }

        private uint U32()
        {
            Ensure(4);
            var value = (uint)(_data[_position]
                               | (_data[_position + 1] << 8)
                               | (_data[_position + 2] << 16)
                               | (_data[_position + 3] << 24));
            _position += 4;
            return value;
        }

        private void Ensure(int count)
        {
            if (count < 0 || _position + count > _data.Length)
            {
                throw new InvalidDataException("头数据不完整");
            }
        }
    }
}
