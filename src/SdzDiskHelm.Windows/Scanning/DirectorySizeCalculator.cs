namespace SdzDiskHelm.Windows.Scanning;

/// <summary>
/// 树图下钻用的轻量统计：列出一个目录的直属子目录，并算各自的总大小。
/// 只在用户点击下钻时调用，不做全局扫描。
/// </summary>
public static class DirectorySizeCalculator
{
    public static IReadOnlyList<(string Name, long Bytes)> ListChildSizes(string path)
    {
        var result = new List<(string Name, long Bytes)>();
        try
        {
            var directory = new DirectoryInfo(path);
            foreach (var child in directory.EnumerateDirectories())
            {
                long bytes = 0;
                try
                {
                    foreach (var file in child.EnumerateFiles("*", SearchOption.AllDirectories))
                    {
                        try
                        {
                            bytes += file.Length;
                        }
                        catch (Exception)
                        {
                            // 单个文件不可读时跳过。
                        }
                    }
                }
                catch (Exception)
                {
                    // 子目录不可读时按 0 计，仍显示出来。
                }

                result.Add((child.Name, bytes));
            }
        }
        catch (Exception)
        {
            // 根目录不可读时返回空。
        }

        return result.OrderByDescending(item => item.Bytes).ToList();
    }
}
