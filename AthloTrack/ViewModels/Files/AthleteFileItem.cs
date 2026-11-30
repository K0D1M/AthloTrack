using System;
using AthloTrack.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AthloTrack.ViewModels.Files;

/// <summary>A file in the profile's «Αρχεία»: title, date and size, and whether it was read.</summary>
public sealed partial class AthleteFileItem(AthleteFile file, bool forCoach) : ObservableObject
{
    public AthleteFile File { get; } = file;
    public string Title => File.Title;

    /// <summary>«30/11/2026 · 24 KB».</summary>
    public string Details => $"{File.CreatedAt.ToLocalTime():dd/MM/yyyy} · {Size(File.SizeBytes)}";

    public bool ForCoach { get; } = forCoach;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNew), nameof(StatusText), nameof(ShowStatus))]
    public partial DateTimeOffset? ReadAt { get; set; } = file.ReadAt;

    /// <summary>The athlete hasn't opened it yet.</summary>
    public bool IsNew => ReadAt is null;

    /// <summary>Coach: «Το είδε 30/11» / «Δεν το έχει δει». Athlete: «Νέο» until opened.</summary>
    public string StatusText => ForCoach
        ? ReadAt is { } at ? $"Το είδε {at.ToLocalTime():dd/MM}" : "Δεν το έχει δει"
        : "Νέο";

    public bool ShowStatus => ForCoach || IsNew;

    public static string Size(int bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{Math.Max(1, (int)Math.Round(bytes / 1024.0))} KB",
        _ => $"{bytes / (1024.0 * 1024):0.#} MB",
    };
}
