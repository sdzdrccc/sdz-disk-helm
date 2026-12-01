using System.Text;
using SdzDiskHelm.Core.Changes;
using SdzDiskHelm.Windows.Storage;

namespace SdzDiskHelm.Windows.Changes;

public sealed class ChangeSetStore
{
    public ChangeSetStore(string rootDirectory) => RootDirectory = rootDirectory;

    public static string DefaultDirectory => Path.Combine(SpecStore.DefaultDirectory, "changes");

    public string RootDirectory { get; }

    public string DirectoryFor(string id) => Path.Combine(RootDirectory, id);

    public string BackupDirectory(string id) => Path.Combine(DirectoryFor(id), "backup");

    private string FilePath(string id) => Path.Combine(DirectoryFor(id), "changeset.json");

    public ChangeSet Create(ChangeSet set)
    {
        Directory.CreateDirectory(DirectoryFor(set.Id));
        Directory.CreateDirectory(BackupDirectory(set.Id));
        Save(set);
        return set;
    }

    public void Save(ChangeSet set)
    {
        var path = FilePath(set.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, ChangeJson.Serialize(set), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    public ChangeSet? Load(string id)
    {
        try
        {
            var path = FilePath(id);
            return File.Exists(path) ? ChangeJson.Deserialize<ChangeSet>(File.ReadAllText(path, Encoding.UTF8)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public IReadOnlyList<ChangeSet> List()
    {
        if (!Directory.Exists(RootDirectory))
        {
            return Array.Empty<ChangeSet>();
        }

        var result = new List<ChangeSet>();
        foreach (var dir in Directory.EnumerateDirectories(RootDirectory))
        {
            var loaded = Load(Path.GetFileName(dir));
            if (loaded is not null)
            {
                result.Add(loaded);
            }
        }

        return result.OrderByDescending(x => x.CreatedAt).ToList();
    }

    public void Prune(int keep = 20)
    {
        if (!Directory.Exists(RootDirectory))
        {
            return;
        }

        // 只按枚举到的目录路径删除：清单里的 Id 可能被篡改（含 ..\ ）或为空，不能用来拼路径。
        var entries = new List<(string Path, ChangeSet Set)>();
        foreach (var dir in Directory.EnumerateDirectories(RootDirectory))
        {
            var name = Path.GetFileName(dir);
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            try
            {
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var loaded = Load(name);
            if (loaded is not null)
            {
                entries.Add((dir, loaded));
            }
        }

        var removable = entries
            .Where(x => !x.Set.Pinned)
            .OrderByDescending(x => x.Set.CreatedAt)
            .Skip(keep);
        foreach (var (path, _) in removable)
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 清理失败不阻塞主流程。
            }
        }
    }
}
