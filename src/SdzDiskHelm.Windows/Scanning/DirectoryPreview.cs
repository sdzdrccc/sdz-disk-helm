namespace SdzDiskHelm.Windows.Scanning;

/// <summary>按需展开时的目录预览：只列直属子目录名，不统计大小。</summary>
public static class DirectoryPreview
{
    public sealed class Result
    {
        public List<string> Directories { get; } = new();
        public bool Denied { get; set; }
    }

    public static Result ListChildDirectories(string path, int limit = 400)
    {
        var result = new Result();
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(path))
            {
                result.Directories.Add(directory);
                if (result.Directories.Count >= limit)
                {
                    break;
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            result.Denied = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException)
        {
            // 目录不可读时按空结果处理。
        }

        result.Directories.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }
}
