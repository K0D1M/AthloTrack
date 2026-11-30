using Supabase.Postgrest.Attributes;
using Supabase.Postgrest.Models;

namespace AthloTrack.Core.Supabase.Rows;

[Table("athlete_files")]
public sealed class AthleteFileRow : BaseModel
{
    [PrimaryKey("id", true)]
    public Guid Id { get; set; }

    [Column("athlete_id")]
    public Guid AthleteId { get; set; }

    [Column("title")]
    public string Title { get; set; } = string.Empty;

    [Column("file_name")]
    public string FileName { get; set; } = string.Empty;

    [Column("storage_path")]
    public string StoragePath { get; set; } = string.Empty;

    [Column("size_bytes")]
    public int SizeBytes { get; set; }

    // Set by the database (guard_athlete_file).
    [Column("created_at", ignoreOnInsert: true, ignoreOnUpdate: true)]
    public DateTimeOffset CreatedAt { get; set; }

    [Column("read_at", ignoreOnInsert: true, ignoreOnUpdate: true)]
    public DateTimeOffset? ReadAt { get; set; }
}
