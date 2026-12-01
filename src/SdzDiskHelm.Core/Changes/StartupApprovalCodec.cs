namespace SdzDiskHelm.Core.Changes;

public static class StartupApprovalCodec
{
    public static bool TryDecode(byte[]? value, out bool enabled)
    {
        enabled = true;
        if (value is null || value.Length == 0)
        {
            return false;
        }

        switch (value[0])
        {
            case 0x02:
            case 0x06:
                enabled = true;
                return true;
            case 0x03:
                enabled = false;
                return true;
            default:
                return false;
        }
    }

    public static byte[] Create(bool enabled)
    {
        var bytes = new byte[12];
        if (enabled)
        {
            bytes[0] = 0x02;
            return bytes;
        }

        bytes[0] = 0x03;
        BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(bytes, 4);
        return bytes;
    }
}
