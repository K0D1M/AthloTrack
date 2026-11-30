using System.Collections.Concurrent;
using AthloTrack.Core.Files;
using AthloTrack.Core.Models;
using AthloTrack.Core.Offline;
using AthloTrack.Core.Supabase;
using AthloTrack.Core.Supabase.Rows;
using Supabase.Postgrest;
using Supabase.Postgrest.Exceptions;

namespace AthloTrack.Core.Data;

public sealed class AthleteFileRepository : IAthleteFileRepository
{
    public const string Bucket = "athlete-files";
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const int MaxBytes = 10 * 1024 * 1024;

    private readonly SupabaseClientFactory _factory;

    // Paths are unique per file (its id), so a kept copy never goes stale.
    private readonly ConcurrentDictionary<string, byte[]> _cache = new();

    public AthleteFileRepository(SupabaseClientFactory factory)
    {
        _factory = factory;
    }

    public async Task<IReadOnlyList<AthleteFile>> GetForAthleteAsync(Guid athleteId)
    {
        var client = await _factory.GetClientAsync();
        var response = await Guard(() => client.From<AthleteFileRow>()
            .Where(x => x.AthleteId == athleteId)
            .Order(x => x.CreatedAt, Constants.Ordering.Descending)
            .Get());
        return response.Models.Select(Map).ToList();
    }

    public async Task<AthleteFile> AddAsync(Guid athleteId, string title, string fileName, byte[] content)
    {
        Check(content);
        var id = Guid.NewGuid();
        var path = $"{athleteId}/{id}.xlsx";
        var client = await _factory.GetClientAsync();

        await Guard(() => client.Storage.From(Bucket).Upload(content, path,
            new global::Supabase.Storage.FileOptions { ContentType = ContentType, Upsert = false }));
        try
        {
            var row = new AthleteFileRow
            {
                Id = id,
                AthleteId = athleteId,
                Title = string.IsNullOrWhiteSpace(title) ? TitleFrom(fileName) : title.Trim(),
                FileName = fileName,
                StoragePath = path,
                SizeBytes = content.Length,
            };
            await Guard(() => client.From<AthleteFileRow>().Insert(row, new QueryOptions { Returning = QueryOptions.ReturnType.Minimal }));
            _cache[path] = content;
            // Read back: the date is the server's (the insert's reply leaves out the columns the server sets).
            var stored = await Guard(() => client.From<AthleteFileRow>().Where(x => x.Id == id).Get());
            return stored.Models.Select(Map).FirstOrDefault() ?? Map(row);
        }
        catch
        {
            // No listing: don't leave the upload behind.
            await RemoveObjectAsync(path);
            throw;
        }
    }

    public async Task DeleteAsync(AthleteFile file)
    {
        var client = await _factory.GetClientAsync();
        await Guard(async () => { await client.From<AthleteFileRow>().Where(x => x.Id == file.Id).Delete(); return true; });
        _cache.TryRemove(file.StoragePath, out _);
        await RemoveObjectAsync(file.StoragePath);
    }

    public async Task<byte[]> DownloadAsync(AthleteFile file)
    {
        if (_cache.TryGetValue(file.StoragePath, out var kept)) return kept;
        var client = await _factory.GetClientAsync();
        var bytes = await Guard(() => client.Storage.From(Bucket)
            .Download(file.StoragePath, (global::Supabase.Storage.TransformOptions?)null, null));
        _cache[file.StoragePath] = bytes;
        return bytes;
    }

    public async Task MarkReadAsync(Guid fileId)
    {
        var client = await _factory.GetClientAsync();
        await Guard(() => client.Rpc("mark_athlete_file_read", new Dictionary<string, object> { ["p_file"] = fileId }));
    }

    /// <summary>Only a readable .xlsx up to 10 MB goes up (checked before uploading).</summary>
    public static void Check(byte[] content)
    {
        if (content.Length > MaxBytes) throw new AthleteFileException("Το αρχείο είναι πάνω από 10 MB.");
        try
        {
            XlsxReader.Read(content);
        }
        catch (XlsxException ex)
        {
            throw new AthleteFileException(ex.Message, ex);
        }
    }

    /// <summary>«Πρόγραμμα Δεκεμβρίου.xlsx» → «Πρόγραμμα Δεκεμβρίου».</summary>
    public static string TitleFrom(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName ?? string.Empty).Trim();
        return name.Length == 0 ? "Αρχείο" : name;
    }

    private async Task RemoveObjectAsync(string path)
    {
        try
        {
            var client = await _factory.GetClientAsync();
            await client.Storage.From(Bucket).Remove(new List<string> { path });
        }
        catch
        {
            // An orphaned object is harmless; don't fail the delete over it.
        }
    }

    internal static AthleteFile Map(AthleteFileRow r) => new()
    {
        Id = r.Id,
        AthleteId = r.AthleteId,
        Title = r.Title,
        FileName = r.FileName,
        StoragePath = r.StoragePath,
        SizeBytes = r.SizeBytes,
        CreatedAt = r.CreatedAt,
        ReadAt = r.ReadAt,
    };

    /// <summary>The database's and storage's refusals, in Greek; network errors pass through (offline handling).</summary>
    private static async Task<T> Guard<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (Exception ex) when (!OfflineState.IsNetworkError(ex) && ex is not AthleteFileException)
        {
            var m = ex.Message;
            var message = m.Contains("PGRST202") || m.Contains("PGRST205") || m.Contains("42P01") || m.Contains("Bucket not found")
                    ? "Τα αρχεία δεν είναι ακόμα διαθέσιμα (λείπει το 023_athlete_files.sql)."
                : m.Contains("exceeded the maximum") || m.Contains("413") ? "Το αρχείο είναι πάνω από 10 MB."
                : m.Contains("mime type") ? "Μόνο αρχεία Excel (.xlsx)."
                : m.Contains("row-level security") || m.Contains("42501") || m.Contains("Unauthorized") ? "Δεν επιτρέπεται."
                : m.Contains("not_found") || m.Contains("Object not found") ? "Το αρχείο δεν βρέθηκε. Ίσως διαγράφηκε."
                : m;
            throw new AthleteFileException(message, ex);
        }
    }
}
