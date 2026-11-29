using System.Text.Json;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Export;

/// <summary>JSON 方案导出（设计文档 §10.4），字段与界面展示一致。</summary>
public static class JsonExporter
{
    public static string Export(PlanReport report)
    {
        var dto = new
        {
            generatedAt = report.GeneratedAt,
            scan = new
            {
                startedAt = report.Scan.StartedAt,
                finishedAt = report.Scan.FinishedAt,
                completeness = report.Scan.CompletenessText,
                incompleteReason = report.Scan.IncompleteReason,
                candidatesTotal = report.Scan.CandidatesTotal,
                candidatesCompleted = report.Scan.CandidatesCompleted,
                deniedDirectories = report.Scan.DeniedDirectories,
                skippedLinks = report.Scan.SkippedLinks,
            },
            spec = new
            {
                version = report.Specification.Version,
                updatedAt = report.Specification.UpdatedAt,
            },
            volumes = report.Volumes.Select(v => new
            {
                id = v.Id,
                driveLetter = v.DriveLetter,
                label = v.Label,
                fileSystem = v.FileSystem,
                totalBytes = v.TotalBytes,
                freeBytes = v.FreeBytes,
                isSystem = v.IsSystem,
                allowedTypes = v.AllowedTypes.OrderBy(t => t).Select(t => t.ToString()),
            }),
            items = report.Items.Select(i => new
            {
                what = i.What,
                path = i.Observation.Path,
                sizeBytes = i.Observation.SizeBytes,
                contentType = i.Observation.ContentType.ToString(),
                confidence = i.Observation.Confidence.ToString(),
                action = i.Action.ToString(),
                risk = i.Risk.ToString(),
                currentVolume = report.Volumes.FirstOrDefault(v => v.Id == i.Observation.VolumeId)?.DriveLetter.ToString(),
                targetVolume = i.TargetDriveLetter?.ToString(),
                targetPath = i.TargetPath,
                reasonNotCompliant = i.ReasonNotCompliant,
                note = i.Note,
                preconditions = i.Preconditions,
                rollback = i.Rollback,
                evidence = i.Observation.MatchEvidence,
                scanState = i.Observation.ScanState.ToString(),
            }),
        };

        return JsonSerializer.Serialize(dto, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        });
    }
}
