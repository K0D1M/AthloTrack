using AthloTrack.Core.Auth;
using AthloTrack.Core.Data;
using AthloTrack.Core.Models;
using AthloTrack.Core.Offline;
using AthloTrack.ViewModels;
using AthloTrack.ViewModels.Files;

namespace AthloTrack.Tests;

/// <summary>«Αρχεία»: the coach sends an athlete Excel files; the athlete reads them in the app.</summary>
public sealed class AthleteFilesTests
{
    private readonly Guid _coachId = Guid.NewGuid();
    private readonly Athlete _maria = new() { Id = Guid.NewGuid(), FullName = "Μαρία Κωνσταντίνου" };
    private readonly FakeAthletes _athletes = new();
    private readonly FakeFiles _files = new();

    public AthleteFilesTests() => _athletes.Items.Add(_maria);

    private static byte[] Xlsx() => XlsxReaderTests.Build(
        [("Πρόγραμμα", "<sheetData><row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>Πιέσεις</t></is></c></row></sheetData>", false)]);

    private async Task<AthleteProfileViewModel> Profile(SessionState session)
    {
        var vm = new AthleteProfileViewModel(_maria.Id, _athletes, new FakeMeasurements(), new FakeWorkouts(), session,
            new FakeAvatars(), files: _files);
        await Task.Delay(50);
        return vm;
    }

    private AthleteFile Stored(string title = "Πρόγραμμα", DateTimeOffset? readAt = null)
    {
        var f = new AthleteFile { Id = Guid.NewGuid(), AthleteId = _maria.Id, Title = title, StoragePath = $"{_maria.Id}/x.xlsx",
            SizeBytes = 24_310, CreatedAt = DateTimeOffset.Now, ReadAt = readAt };
        _files.Items.Add(f);
        _files.Content[f.Id] = Xlsx();
        return f;
    }

    [Fact]
    public async Task The_coach_always_sees_the_section_the_athlete_only_with_files()
    {
        Assert.True((await Profile(Sessions.Coach(_coachId))).ShowFilesSection);
        Assert.False((await Profile(Sessions.Athlete(_maria.Id, _coachId))).ShowFilesSection);

        Stored();
        var athlete = await Profile(Sessions.Athlete(_maria.Id, _coachId));
        Assert.True(athlete.ShowFilesSection);
        Assert.Equal("Νέο", athlete.Files.Single().StatusText);
    }

    [Fact]
    public async Task The_coach_sees_whether_it_was_opened()
    {
        Stored("Α");
        Stored("Β", readAt: new DateTimeOffset(2026, 11, 3, 10, 0, 0, TimeSpan.Zero));
        var vm = await Profile(Sessions.Coach(_coachId));

        Assert.Equal("Δεν το έχει δει", vm.Files[0].StatusText);
        Assert.Equal("Το είδε 03/11", vm.Files[1].StatusText);
        Assert.Equal("24 KB", AthleteFileItem.Size(24_310));
    }

    [Fact]
    public async Task A_picked_file_gets_its_name_as_title_and_is_sent()
    {
        var vm = await Profile(Sessions.Coach(_coachId));

        vm.FilePicked("Πρόγραμμα Δεκεμβρίου.xlsx", Xlsx());
        Assert.True(vm.IsFileSheetOpen);
        Assert.Equal("Πρόγραμμα Δεκεμβρίου", vm.FileTitle);

        vm.FileTitle = "Δεκέμβριος";
        await vm.SendFileCommand.ExecuteAsync(null);

        Assert.False(vm.IsFileSheetOpen);
        Assert.Equal("Δεκέμβριος", _files.Items.Single().Title);
        Assert.Equal("Στάλθηκε το «Δεκέμβριος». Ο αθλητής παίρνει ειδοποίηση.", vm.FilesMessage);
        Assert.Single(vm.Files);
    }

    [Fact]
    public async Task Not_an_xlsx_is_refused_before_uploading()
    {
        var vm = await Profile(Sessions.Coach(_coachId));

        vm.FilePicked("παλιό.xls", "όχι excel"u8.ToArray());

        Assert.False(vm.IsFileSheetOpen);
        Assert.Contains(".xlsx", vm.FilesError);
        Assert.Empty(_files.Items);
    }

    [Fact]
    public async Task Deleting_asks_first()
    {
        Stored();
        var vm = await Profile(Sessions.Coach(_coachId));

        vm.DeleteFileCommand.Execute(vm.Files.Single());
        Assert.True(vm.IsConfirming);
        Assert.Single(_files.Items);

        await vm.ConfirmCommand.ExecuteAsync(null);
        Assert.Empty(_files.Items);
        Assert.Empty(vm.Files);
    }

    [Fact]
    public async Task The_athlete_opening_it_marks_it_read_once()
    {
        var file = Stored();
        var viewer = new XlsxViewerViewModel(_files, Sessions.Athlete(_maria.Id, _coachId), file);
        await Task.Delay(100);

        Assert.Null(viewer.ErrorMessage);
        Assert.Equal("Πρόγραμμα", viewer.SelectedSheet!.Name);
        Assert.False(viewer.HasSeveralSheets);
        Assert.Equal([file.Id], _files.MarkedRead);

        // The coach looking doesn't count.
        _ = new XlsxViewerViewModel(_files, Sessions.Coach(_coachId), Stored());
        await Task.Delay(100);
        Assert.Single(_files.MarkedRead);
    }

    [Fact]
    public async Task A_file_that_doesnt_open_says_why()
    {
        var file = Stored();
        _files.Content[file.Id] = "σπασμένο"u8.ToArray();
        var viewer = new XlsxViewerViewModel(_files, Sessions.Athlete(_maria.Id, _coachId), file);
        await Task.Delay(100);

        Assert.Contains(".xlsx", viewer.ErrorMessage);
        Assert.Empty(_files.MarkedRead);
    }

    [Fact]
    public void A_wide_sheet_fits_the_phone_until_the_user_zooms()
    {
        var viewer = new XlsxViewerViewModel(_files, Sessions.Coach(_coachId), Stored());

        viewer.FitWidth(800, 390);
        Assert.Equal(0.75, viewer.Zoom); // never smaller: still readable
        viewer.FitWidth(450, 390);
        Assert.Equal(0.87, viewer.Zoom);
        viewer.FitWidth(300, 390);
        Assert.Equal(1, viewer.Zoom);

        viewer.ZoomInCommand.Execute(null);
        viewer.FitWidth(800, 390);
        Assert.Equal(1.25, viewer.Zoom); // the user's zoom stays
    }

    // ---- without internet (Android) ----

    [Fact]
    public async Task Without_internet_the_list_and_opened_files_come_from_the_phone()
    {
        var session = new SessionState { AuthUserId = Guid.NewGuid() };
        var cache = new OfflineCache(new MemoryOfflineStore(), session);
        var state = new OfflineState();
        var (proxy, net) = OfflineTests.Flaky<IAthleteFileRepository>.Wrap(_files);
        var files = new CachedAthleteFileRepository(proxy, cache, state);
        var opened = Stored("Ανοιγμένο");
        var notOpened = Stored("Όχι ακόμα");

        await files.GetForAthleteAsync(_maria.Id);
        await files.DownloadAsync(opened);

        net.Offline = true;
        Assert.Equal(2, (await files.GetForAthleteAsync(_maria.Id)).Count);
        Assert.True(state.IsOffline);
        Assert.Equal(_files.Content[opened.Id], await files.DownloadAsync(opened));
        var ex = await Assert.ThrowsAsync<OfflineException>(() => files.DownloadAsync(notOpened));
        Assert.Contains("αφού το ανοίξεις μία φορά", ex.Message);
        await Assert.ThrowsAsync<OfflineException>(() => files.AddAsync(_maria.Id, "x", "x.xlsx", Xlsx()));
        await files.MarkReadAsync(opened.Id); // quietly skipped
    }

    private sealed class FakeFiles : IAthleteFileRepository
    {
        public List<AthleteFile> Items { get; } = new();
        public Dictionary<Guid, byte[]> Content { get; } = new();
        public List<Guid> MarkedRead { get; } = new();

        public Task<IReadOnlyList<AthleteFile>> GetForAthleteAsync(Guid athleteId) =>
            Task.FromResult<IReadOnlyList<AthleteFile>>(Items.Where(f => f.AthleteId == athleteId).ToList());

        public Task<AthleteFile> AddAsync(Guid athleteId, string title, string fileName, byte[] content)
        {
            var f = new AthleteFile { Id = Guid.NewGuid(), AthleteId = athleteId, Title = title, FileName = fileName,
                SizeBytes = content.Length, CreatedAt = DateTimeOffset.Now };
            Items.Add(f);
            Content[f.Id] = content;
            return Task.FromResult(f);
        }

        public Task DeleteAsync(AthleteFile file)
        {
            Items.RemoveAll(f => f.Id == file.Id);
            return Task.CompletedTask;
        }

        public Task<byte[]> DownloadAsync(AthleteFile file) => Task.FromResult(Content[file.Id]);

        public Task MarkReadAsync(Guid fileId)
        {
            MarkedRead.Add(fileId);
            return Task.CompletedTask;
        }
    }
}
