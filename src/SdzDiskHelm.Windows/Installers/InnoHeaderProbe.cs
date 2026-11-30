using System.Text;

namespace SdzDiskHelm.Windows.Installers;

/// <summary>Inno Setup 数据块在 exe 里的位置。</summary>
public readonly record struct InnoHeaderLocation(long Offset, int StoredSize, bool Compressed, string Version);

/// <summary>
/// 用 Inno Setup 的 setup header 指纹判断 exe 是否真的是 Inno 安装器：
/// 版本串后跟 64 字节标识块，再跟 CRC32（覆盖 size+压缩标志 5 字节）。
/// 只读文件的流式扫描，不解压、不执行。
/// </summary>
public static class InnoHeaderProbe
{
    private static readonly byte[] Signature = Encoding.ASCII.GetBytes("Inno Setup Setup Data (");

    public static bool HasSetupData(string path) => TryLocate(path, out _);

    public static bool TryLocate(string path, out InnoHeaderLocation location)
    {
        location = default;
        try
        {
            using var stream = File.OpenRead(path);
            var length = stream.Length;
            const int chunkSize = 1 << 20;
            var overlap = Signature.Length + 96;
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
                var index = 0;
                while ((index = IndexOf(buffer, total, Signature, index)) >= 0)
                {
                    if (index + 73 <= total)
                    {
                        var expected = ReadUInt32(buffer, index + 64);
                        var storedSize = ReadUInt32(buffer, index + 68);
                        var actual = Crc32(buffer, index + 68, 5);
                        var position = baseOffset + index;
                        if (expected == actual
                            && storedSize > 0
                            && storedSize <= int.MaxValue
                            && position + 73 + storedSize <= length)
                        {
                            var versionBytes = new byte[64];
                            Buffer.BlockCopy(buffer, index, versionBytes, 0, 64);
                            var version = Encoding.ASCII.GetString(versionBytes);
                            var nul = version.IndexOf('\0');
                            if (nul >= 0)
                            {
                                version = version[..nul];
                            }

                            location = new InnoHeaderLocation(
                                position, (int)storedSize, buffer[index + 72] != 0, version);
                            return true;
                        }
                    }

                    index++;
                }

                var keep = Math.Min(total, overlap);
                Array.Copy(buffer, total - keep, buffer, 0, keep);
                baseOffset += total - keep;
                carry = keep;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static int IndexOf(byte[] buffer, int length, byte[] pattern, int start)
    {
        var last = length - pattern.Length;
        for (var i = Math.Max(0, start); i <= last; i++)
        {
            var match = true;
            for (var j = 0; j < pattern.Length; j++)
            {
                if (buffer[i + j] != pattern[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return i;
            }
        }

        return -1;
    }

    private static uint ReadUInt32(byte[] buffer, int offset) =>
        (uint)(buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16) | (buffer[offset + 3] << 24));

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            }

            table[i] = value;
        }

        return table;
    }

    internal static uint Crc32(byte[] buffer, int offset, int count)
    {
        var crc = 0xFFFFFFFFu;
        for (var i = 0; i < count; i++)
        {
            crc = CrcTable[(crc ^ buffer[offset + i]) & 0xFF] ^ (crc >> 8);
        }

        return crc ^ 0xFFFFFFFFu;
    }
}
