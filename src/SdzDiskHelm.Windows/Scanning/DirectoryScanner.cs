using System.Diagnostics;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Windows.Scanning;

public sealed class ScanCandidate
{
    public required string Path { get; init; }
    public required string VolumeId { get; init; }
}

public sealed class ScanProgress
{
    public string CurrentPath { get; init; } = "";
    public int DirectoriesScanned { get; init; }
    public long FilesScanned { get; init; }
    public long BytesMeasured { get; init; }
    public int CandidatesDone { get; init; }
    public int CandidatesTotal { get; init; }
    public TimeSpan Elapsed { get; init; }
}

public sealed class ScanResult
{
    public List<DirectoryObservation> Observations { get; } = new();
    public ScanMeta Meta { get; } = new();
}

/// <summary>
/// 只读目录扫描器（设计文档 §7）。不读取文件内容、不计算哈希、不跟随 Junction。
/// </summary>
public sealed class DirectoryScanner
{
    private const int ProgressInterval = 32;
    private const int MaxChildNames = 32;

    public ScanResult Scan(
        IReadOnlyList<ScanCandidate> candidates,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var result = new ScanResult();
        var stopwatch = Stopwatch.StartNew();
        var state = new WalkState();
        var directoriesScanned = 0;
        long bytesMeasured = 0;
        long filesScanned = 0;

        result.Meta.StartedAt = DateTimeOffset.Now;
        result.Meta.CandidatesTotal = candidates.Count;

        foreach (var candidate in candidates)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                result.Meta.Cancelled = true;
                break;
            }

            var observation = new DirectoryObservation
            {
                Path = Path.GetFullPath(candidate.Path),
                VolumeId = candidate.VolumeId,
                ParentPath = Path.GetDirectoryName(candidate.Path),
            };

            if (!Directory.Exists(observation.Path))
            {
                observation.ScanState = ScanState.Skipped;
                result.Observations.Add(observation);
                result.Meta.CandidatesCompleted++;
                continue;
            }

            var stats = new DirStats();
            try
            {
                stats = Walk(observation.Path, observation, state, isRoot: true, cancellationToken,
                    ref directoriesScanned, ref filesScanned, () =>
                    {
                        progress?.Report(new ScanProgress
                        {
                            CurrentPath = observation.Path,
                            DirectoriesScanned = directoriesScanned,
                            FilesScanned = filesScanned,
                            BytesMeasured = bytesMeasured,
                            CandidatesDone = result.Meta.CandidatesCompleted,
                            CandidatesTotal = result.Meta.CandidatesTotal,
                            Elapsed = stopwatch.Elapsed,
                        });
                    });
            }
            catch (OperationCanceledException)
            {
                result.Meta.Cancelled = true;
                break;
            }

            observation.SizeBytes = stats.Bytes;
            observation.FileCount = stats.Files;
            observation.DirectoryCount = Math.Max(0, stats.Directories - 1);
            observation.LastWriteFrom = stats.LastWriteFrom;
            observation.LastWriteTo = stats.LastWriteTo;
            observation.DeniedDirectories = stats.Denied;
            observation.SkippedLinks = stats.Links;
            result.Meta.DeniedDirectories += stats.Denied;
            result.Meta.BusyDirectories += stats.Busy;
            result.Meta.SkippedLinks += stats.Links;
            result.Meta.CandidatesCompleted++;
            bytesMeasured += stats.Bytes;
            filesScanned += stats.Files;

            result.Observations.Add(observation);

            progress?.Report(new ScanProgress
            {
                CurrentPath = observation.Path,
                DirectoriesScanned = directoriesScanned,
                FilesScanned = filesScanned,
                BytesMeasured = bytesMeasured,
                CandidatesDone = result.Meta.CandidatesCompleted,
                CandidatesTotal = result.Meta.CandidatesTotal,
                Elapsed = stopwatch.Elapsed,
            });
        }

        result.Meta.FinishedAt = DateTimeOffset.Now;
        return result;
    }

    private static DirStats Walk(
        string directory,
        DirectoryObservation root,
        WalkState state,
        bool isRoot,
        CancellationToken cancellationToken,
        ref int directoriesScanned,
        ref long filesScanned,
        Action reportProgress)
    {
        cancellationToken.ThrowIfCancellationRequested();
        directoriesScanned++;
        state.DirectoriesScanned++;

        if (state.DirectoriesScanned % ProgressInterval == 0)
        {
            reportProgress();
        }

        var stats = new DirStats { Directories = 1 };
        IEnumerable<FileSystemInfo> entries;
        try
        {
            entries = new DirectoryInfo(directory).EnumerateFileSystemInfos();
        }
        catch (UnauthorizedAccessException)
        {
            stats.Denied++;
            if (isRoot)
            {
                root.ScanState = ScanState.PermissionDenied;
            }

            return stats;
        }
        catch (DirectoryNotFoundException)
        {
            stats.Busy++;
            return stats;
        }
        catch (IOException)
        {
            stats.Busy++;
            return stats;
        }

        IEnumerator<FileSystemInfo>? enumerator = null;
        try
        {
            enumerator = entries.GetEnumerator();
            while (true)
            {
                FileSystemInfo entry;
                try
                {
                    if (!enumerator.MoveNext())
                    {
                        break;
                    }

                    entry = enumerator.Current;
                }
                catch (UnauthorizedAccessException)
                {
                    stats.Denied++;
                    break;
                }
                catch (IOException)
                {
                    stats.Busy++;
                    break;
                }

                if (isRoot && root.ChildNames.Count < MaxChildNames)
                {
                    root.ChildNames.Add(entry.Name);
                }

                FileAttributes attributes;
                try
                {
                    attributes = entry.Attributes;
                }
                catch (IOException)
                {
                    stats.Busy++;
                    continue;
                }

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    stats.Links++;
                    continue;
                }

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    var child = Walk(entry.FullName, root, state, isRoot: false, cancellationToken,
                        ref directoriesScanned, ref filesScanned, reportProgress);
                    stats.Add(child);
                }
                else
                {
                    long length = 0;
                    try
                    {
                        length = ((FileInfo)entry).Length;
                    }
                    catch (IOException)
                    {
                        stats.Busy++;
                    }

                    stats.Files++;
                    filesScanned++;
                    stats.Bytes += length;

                    var lastWrite = entry.LastWriteTimeUtc;
                    if (stats.LastWriteFrom is null || lastWrite < stats.LastWriteFrom)
                    {
                        stats.LastWriteFrom = lastWrite;
                    }

                    if (stats.LastWriteTo is null || lastWrite > stats.LastWriteTo)
                    {
                        stats.LastWriteTo = lastWrite;
                    }
                }
            }
        }
        finally
        {
            enumerator?.Dispose();
        }

        return stats;
    }

    private sealed class WalkState
    {
        public int DirectoriesScanned;
    }

    private sealed class DirStats
    {
        public long Bytes;
        public int Files;
        public int Directories;
        public int Denied;
        public int Busy;
        public int Links;
        public DateTime? LastWriteFrom;
        public DateTime? LastWriteTo;

        public void Add(DirStats other)
        {
            Bytes += other.Bytes;
            Files += other.Files;
            Directories += other.Directories;
            Denied += other.Denied;
            Busy += other.Busy;
            Links += other.Links;

            if (other.LastWriteFrom is not null
                && (LastWriteFrom is null || other.LastWriteFrom < LastWriteFrom))
            {
                LastWriteFrom = other.LastWriteFrom;
            }

            if (other.LastWriteTo is not null
                && (LastWriteTo is null || other.LastWriteTo > LastWriteTo))
            {
                LastWriteTo = other.LastWriteTo;
            }
        }
    }
}
