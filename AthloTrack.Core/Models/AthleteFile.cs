namespace AthloTrack.Core.Models;

/// <summary>«Αρχεία» (023): an Excel file the coach sent an athlete.</summary>
public sealed class AthleteFile
{
    public Guid Id { get; set; }
    public Guid AthleteId { get; set; }
    public string Title { get; set; } = string.Empty;

    /// <summary>The name on the coach's device, e.g. «Πρόγραμμα Δεκεμβρίου.xlsx».</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>In the "athlete-files" bucket: {athlete_id}/{id}.xlsx.</summary>
    public string StoragePath { get; set; } = string.Empty;

    public int SizeBytes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the athlete first opened it; null shows «Νέο».</summary>
    public DateTimeOffset? ReadAt { get; set; }
}
