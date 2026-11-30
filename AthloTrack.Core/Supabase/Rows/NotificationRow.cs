using Supabase.Postgrest.Attributes;
using Supabase.Postgrest.Models;

namespace AthloTrack.Core.Supabase.Rows;

[Table("notifications")]
public sealed class NotificationRow : BaseModel
{
    [PrimaryKey("id", false)]
    public Guid Id { get; set; }

    [Column("athlete_id")]
    public Guid AthleteId { get; set; }

    [Column("type")]
    public string Type { get; set; } = "new_workout";

    [Column("recipient")]
    public string Recipient { get; set; } = "athlete";

    [Column("message")]
    public string Message { get; set; } = string.Empty;

    [Column("related_workout_id")]
    public Guid? RelatedWorkoutId { get; set; }

    // 018: the «Έντυπο» copy a new_form / form_submitted notification is about.
    [Column("related_form_assignment_id", ignoreOnInsert: true, ignoreOnUpdate: true)]
    public Guid? RelatedFormAssignmentId { get; set; }

    // 023: the «Αρχεία» file a new_file notification is about.
    [Column("related_athlete_file_id", ignoreOnInsert: true, ignoreOnUpdate: true)]
    public Guid? RelatedAthleteFileId { get; set; }

    [Column("is_read")]
    public bool IsRead { get; set; }

    // Set by the database: sending the model's default would store 0001-01-01.
    [Column("created_at", ignoreOnInsert: true, ignoreOnUpdate: true)]
    public DateTimeOffset CreatedAt { get; set; }
}
