using AthloTrack.Core.Models;

namespace AthloTrack.Core.Data;

/// <summary>«Αρχεία» (023): Excel files from the coach to an athlete.</summary>
public interface IAthleteFileRepository
{
    /// <summary>The athlete's files, newest first.</summary>
    Task<IReadOnlyList<AthleteFile>> GetForAthleteAsync(Guid athleteId);

    /// <summary>Coach: uploads the file and lists it for the athlete (who gets a notification).</summary>
    Task<AthleteFile> AddAsync(Guid athleteId, string title, string fileName, byte[] content);

    /// <summary>Coach: removes the file and its listing.</summary>
    Task DeleteAsync(AthleteFile file);

    /// <summary>The file's bytes (kept once downloaded).</summary>
    Task<byte[]> DownloadAsync(AthleteFile file);

    /// <summary>Athlete: they opened it (the «Νέο» dot goes).</summary>
    Task MarkReadAsync(Guid fileId);
}

public sealed class AthleteFileException(string message, Exception? inner = null) : Exception(message, inner);
