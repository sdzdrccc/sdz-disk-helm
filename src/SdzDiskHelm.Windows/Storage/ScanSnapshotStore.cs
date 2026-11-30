using System.Text;
using System.Text.Json;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Windows.Storage;

/// <summary>扫描快照的本地存取：写入数据目录，启动时载入，避免每次打开都重新扫描。</summary>
public sealed class ScanSnapshotStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
    };

    public ScanSnapshotStore(string filePath)
    {
        FilePath = filePath;
    }

    public static string DefaultPath => Path.Combine(SpecStore.DefaultDirectory, "last-scan.json");

    public string FilePath { get; }

    public void Save(ScanSnapshot snapshot)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        snapshot.SavedAt = DateTimeOffset.Now;
        File.WriteAllText(FilePath, JsonSerializer.Serialize(snapshot, Options), new UTF8Encoding(false));
    }

    public ScanSnapshot? Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return null;
            }

            var snapshot = JsonSerializer.Deserialize<ScanSnapshot>(File.ReadAllText(FilePath, Encoding.UTF8), Options);
            return snapshot is { Observations.Count: > 0 } ? snapshot : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
