using AthloTrack.Core.Auth;
using AthloTrack.Core.Data;
using AthloTrack.Core.Models;
using AthloTrack.Core.Push;
using AthloTrack.Core.Supabase;
using AthloTrack.ViewModels;

namespace AthloTrack.Tests;

/// <summary>Πρόσφατα: today first, then what needs attention, then the news.</summary>
public sealed class RecentTests
{
    private static readonly DateTime Now = DateTime.Today.AddHours(9);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);
    private readonly Guid _coachId = Guid.NewGuid();
    private readonly FakeWorkouts _workouts = new();
    private readonly FakeAthletes _athletes = new();
    private readonly FakeForms _forms = new();
    private readonly FakeNews _news = new();
    private readonly Athlete _maria = new() { Id = Guid.NewGuid(), FullName = "Μαρία Κ.", AuthUserId = Guid.NewGuid() };
    private readonly Athlete _nikos = new() { Id = Guid.NewGuid(), FullName = "Νίκος Α.", AuthUserId = Guid.NewGuid() };

    public RecentTests() => _athletes.Items.AddRange([_maria, _nikos]);

    private WorkoutProgram Add(Athlete a, int day, Action<WorkoutProgram>? set = null, TimeOnly? time = null)
    {
        var w = new WorkoutProgram { Id = Guid.NewGuid(), AthleteId = a.Id, Content = "Πιέσεις πάγκου", TargetDate = Today.AddDays(day), StartTime = time };
        set?.Invoke(w);
        _workouts.Items.Add(w);
        return w;
    }

    private void SendForm(Athlete a, string title, bool submitted = false)
    {
        var form = new FormDefinition { Id = Guid.NewGuid(), Title = title };
        _forms.Forms.Add(form);
        _forms.Copies.Add(new FormAssignment { Id = Guid.NewGuid(), FormId = form.Id, AthleteId = a.Id, SubmittedAt = submitted ? DateTimeOffset.Now : null });
    }

    private async Task<RecentViewModel> OpenAsync(SessionState session, string? name = null)
    {
        session.DisplayName = name;
        var push = new PushPromptViewModel(new PushRegistrationService(new SupabaseClientFactory(new SupabaseConfig { Url = "https://x.supabase.co", AnonKey = "k" }), []));
        var vm = new RecentViewModel(session, _athletes, _news, new FakeAvatars(), new FakeCoach(_coachId), push, _workouts, _forms) { Now = () => Now };
        await Task.Delay(50);
        await vm.RefreshAsync();
        return vm;
    }

    private Task<RecentViewModel> CoachAsync() => OpenAsync(Sessions.Coach(_coachId), "Γιώργος Παπαδόπουλος");
    private Task<RecentViewModel> AthleteAsync() => OpenAsync(Sessions.Athlete(_maria.Id, _coachId), "Μαρία Κ.");

    [Fact]
    public async Task The_coach_sees_todays_workouts_by_time_and_the_counters()
    {
        Add(_nikos, 0, time: new TimeOnly(18, 30));
        Add(_maria, 0, w => w.AcceptedAt = DateTimeOffset.Now, new TimeOnly(8, 0));
        Add(_maria, 0, w => w.CancelledAt = DateTimeOffset.Now, new TimeOnly(7, 0));
        Add(_maria, 1);
        Add(_nikos, -40); // unanswered, long ago
        SendForm(_maria, "Ιστορικό υγείας");
        SendForm(_nikos, "Συγκατάθεση", submitted: true);

        var vm = await CoachAsync();

        Assert.Equal("Καλημέρα, Γιώργο", vm.Greeting);
        Assert.EndsWith(Today.ToString("dd/MM", System.Globalization.CultureInfo.InvariantCulture), vm.DateText);
        Assert.Equal((2, 1, 1), (vm.TodayCount, vm.OverdueCount, vm.PendingFormsCount)); // the cancelled one isn't counted
        Assert.Equal("Σήμερα", vm.DayTitle);
        Assert.Null(vm.DayNote);
        Assert.Equal(["Θα το κάνει", "Αναμένει απάντηση", "Ακυρώθηκε"], vm.DayRows.Select(r => r.Workout!.StatusText));
        Assert.StartsWith("08:00 · Πιέσεις", vm.DayRows[0].Text);
    }

    [Fact]
    public async Task Without_workouts_today_the_next_day_shows()
    {
        Add(_maria, 5);
        Add(_nikos, 1);
        Add(_maria, 1, w => w.CancelledAt = DateTimeOffset.Now);

        var vm = await CoachAsync();

        Assert.Equal(0, vm.TodayCount);
        Assert.Equal("Αύριο", vm.DayTitle);
        Assert.Equal("Καμία προπόνηση σήμερα. Οι επόμενες:", vm.DayNote);
        Assert.Equal(2, vm.DayRows.Count);

        _workouts.Items.Clear();
        await vm.RefreshAsync();
        Assert.Empty(vm.DayRows);
        Assert.Contains("ούτε προγραμματισμένη", vm.DayNote);
    }

    [Fact]
    public async Task Attention_one_row_per_athlete_for_two_weeks_then_the_forms()
    {
        var last = Add(_maria, -2);
        Add(_maria, -5);
        Add(_nikos, -14);
        Add(_nikos, -15);                                                    // too old for here
        Add(_nikos, -1, w => w.CompletedAt = DateTimeOffset.Now);            // answered
        SendForm(_nikos, "Ιστορικό υγείας");

        var vm = await CoachAsync();

        Assert.Equal(["Μαρία Κ.", "Νίκος Α.", "Νίκος Α."], vm.AttentionRows.Select(r => r.Title));
        Assert.StartsWith("2 ασκησιολόγια χωρίς απάντηση", vm.AttentionRows[0].Text);
        Assert.Contains("«Ιστορικό υγείας»", vm.AttentionRows[2].Text);

        (Guid, Guid)? workout = null;
        Guid? form = null;
        vm.OpenWorkoutRequested += (a, w) => workout = (a, w);
        vm.OpenFormRequested += c => form = c;
        vm.OpenRowCommand.Execute(vm.AttentionRows[0]);
        vm.OpenRowCommand.Execute(vm.AttentionRows[2]);
        Assert.Equal((_maria.Id, last.Id), workout);
        Assert.Equal(_forms.Copies.Single().Id, form);
    }

    [Fact]
    public async Task Long_lists_show_five_rows_and_the_rest_on_request()
    {
        for (var i = 0; i < 8; i++) SendForm(_maria, $"Έντυπο {i}");
        for (var i = 0; i < 7; i++) _news.Items.Add(new AppNotification { Id = Guid.NewGuid(), AthleteId = _maria.Id, Type = "workout_completed", Message = "Ο/Η Μαρία Κ. ολοκλήρωσε" });

        var vm = await CoachAsync();

        Assert.Equal((5, true, "Εμφάνιση όλων (8)"), (vm.AttentionRows.Count, vm.HasMoreAttention, vm.MoreAttentionText));
        vm.ShowAllAttentionCommand.Execute(null);
        Assert.Equal((8, false), (vm.AttentionRows.Count, vm.HasMoreAttention));

        Assert.Equal((5, "Περισσότερα (2)", "7 νέες"), (vm.NewsRows.Count, vm.MoreNewsText, vm.NotificationsSummary));
        Assert.Equal("Μαρία Κ.", vm.NewsRows[0].Name);
        await vm.ReadItemCommand.ExecuteAsync(vm.NewsRows[0]);
        Assert.Equal((5, "6 νέες"), (vm.NewsRows.Count, vm.NotificationsSummary)); // the next one moves up
        await vm.MarkAllReadCommand.ExecuteAsync(null);
        Assert.False(vm.HasNotifications);
        Assert.Equal(7, _news.Read.Distinct().Count());
    }

    [Fact]
    public async Task The_athlete_answers_the_next_workout_here()
    {
        var next = Add(_maria, 0);
        Add(_maria, -3);
        SendForm(_maria, "Ιστορικό υγείας");
        var vm = await AthleteAsync();

        Assert.Equal("Καλημέρα, Μαρία", vm.Greeting);
        Assert.False(vm.ShowDay);
        Assert.Equal(next.Id, vm.Workouts.Next!.Program.Id);
        Assert.Equal("Ολοκληρώθηκε ή όχι; Πάτησε για να απαντήσεις.", vm.AttentionRows[0].Text);
        Assert.Equal("Ιστορικό υγείας", vm.AttentionRows[1].Text);
        Assert.Equal("Νίκος Προπονητής", vm.CoachName);

        await vm.Workouts.AcceptWorkoutCommand.ExecuteAsync(vm.Workouts.Next);
        Assert.True(vm.Workouts.Confirm.IsOpen); // «Σίγουρα;», as in Προπονήσεις
        await vm.Workouts.Confirm.ConfirmCommand.ExecuteAsync(null);
        Assert.True(vm.Workouts.Next!.CanComplete);

        _workouts.Items.Clear();
        await vm.RefreshAsync();
        Assert.True(vm.ShowNoNext);
    }

    [Fact]
    public async Task News_and_forms_failing_leaves_the_workouts()
    {
        Add(_maria, 0);
        _news.Fails = true;
        var vm = await CoachAsync();

        Assert.Single(vm.DayRows);
        Assert.False(vm.IsLoading);
        Assert.False(vm.HasNotifications);
    }

    [Fact]
    public async Task A_counter_opens_the_list_without_changing_the_users_own_filter()
    {
        Add(_maria, 0);
        Add(_maria, 3);
        var prefs = new InMemoryAppPreferences();
        var page = new WorkoutsViewModel(_workouts, _athletes, Sessions.Coach(_coachId), preferences: prefs);
        await Task.Delay(50);

        page.ShowFilter(WorkoutFilter.Today);

        Assert.Single(page.Groups.SelectMany(g => g.Items));
        Assert.True(page.Filters.Single(f => f.Filter == WorkoutFilter.Today).IsSelected);
        Assert.Null(prefs.Get("workouts.filter"));
    }

    private sealed class FakeNews : INotificationRepository
    {
        public List<AppNotification> Items { get; } = new();
        public List<Guid> Read { get; } = new();
        public bool Fails;

        private Task<IReadOnlyList<AppNotification>> Unread() => Fails
            ? Task.FromException<IReadOnlyList<AppNotification>>(new HttpRequestException("offline"))
            : Task.FromResult<IReadOnlyList<AppNotification>>(Items.Where(n => !Read.Contains(n.Id)).ToList());

        public Task<IReadOnlyList<AppNotification>> GetUnreadForAthleteAsync(Guid athleteId) => Unread();
        public Task<IReadOnlyList<AppNotification>> GetUnreadForCoachAsync() => Unread();
        public Task MarkReadAsync(Guid id) { Read.Add(id); return Task.CompletedTask; }
        public Task<AppNotification?> GetByIdAsync(Guid id) => Task.FromResult(Items.FirstOrDefault(n => n.Id == id));
    }

    private sealed class FakeCoach(Guid coachId) : ICoachRepository
    {
        public Task<Coach?> GetByAuthUserIdAsync(Guid id) => Task.FromResult<Coach?>(null);
        public Task<Coach?> GetByIdAsync(Guid id) => Task.FromResult(id == coachId ? new Coach { Id = id, FullName = "Νίκος Προπονητής" } : null);
        public Task SetProfileImagePathAsync(Guid id, string? path) => Task.CompletedTask;
        public Task ClearMustSetPasswordAsync(Guid id) => Task.CompletedTask;
    }
}
