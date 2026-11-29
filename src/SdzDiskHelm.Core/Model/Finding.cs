namespace SdzDiskHelm.Core.Model;

/// <summary>一条规范差异发现（设计文档 §6.5）。</summary>
public sealed class Finding
{
    public required DirectoryObservation Observation { get; init; }
    public required VolumeRecord Volume { get; init; }

    /// <summary>当前内容类型是否落在该卷允许集合内。</summary>
    public bool IsCompliant { get; init; }

    /// <summary>差异说明；符合规范时为空。</summary>
    public string Difference { get; init; } = "";

    public ContentType CurrentType => Observation.ContentType;

    public Confidence Confidence => Observation.Confidence;

    public string Evidence { get; init; } = "";
}
