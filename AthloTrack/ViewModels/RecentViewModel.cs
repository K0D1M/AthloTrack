using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using AthloTrack.Core.Auth;
using AthloTrack.Core.Data;
using AthloTrack.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AthloTrack.ViewModels;

/// <summary>
/// Πρόσφατα, today first. Coach: today's workouts (or the next day that has some), what needs
/// attention, the news. Athlete: their next workout with its answers, what they still owe, the news.
/// The workouts come from a <see cref="WorkoutsViewModel"/> of its own: the same loading, offline
/// copy, answers and «Σίγουρα;» as Προπονήσεις.
/// </summary>
public partial class RecentViewModel : ViewModelBase, IRefreshable
{
    /// <summary>An unanswered workout older than this no longer asks for attention here.</summary>
    internal const int AttentionDays = 14;

    /// <summary>Rows shown at first in «Χρειάζονται προσοχή» and «Νέα».</summary>
    internal const int Rows = 5;

    private static readonly string[] Days = ["Κυριακή", "Δευτέρα", "Τρίτη", "Τετάρτη", "Πέμπτη", "Παρασκευή", "Σάββατο"];

    /// <summary>Pull down / ⟳: reload in place (a load already running covers it).</summary>
    public Task RefreshAsync() => IsLoading ? Task.CompletedTask : LoadAsync();

    private readonly SessionState _session;
    private readonly INotificationRepository _notifications;
    private readonly IAvatarService _avatars;
    private readonly ICoachRepository _coaches;
    private readonly IFormRepository? _forms;

    public RecentViewModel(SessionState session, IAthleteRepository athletes, INotificationRepository notifications, IAvatarService avatars,
        ICoachRepository coaches, PushPromptViewModel pushPrompt, IWorkoutRepository workouts, IFormRepository? forms = null,
        AthloTrack.Services.WorkoutAnswerSettings? answerSettings = null)
    {
        _forms = forms;
        Push = pushPrompt;
        _avatars = avatars;
        _coaches = coaches;
        _session = session;
        _notifications = notifications;
        // Without preferences: the filter and order chosen in Προπονήσεις are that page's.
        Workouts = new WorkoutsViewModel(workouts, athletes, session, answerSettings);
        Workouts.Loaded += ShowWorkouts; // again after every answer
        _ = LoadAsync(Workouts.FirstLoad);
    }

    public WorkoutsViewModel Workouts { get; }

    /// <summary>The clock; a test can fix it.</summary>
    public Func<DateTime> Now { get; set; } = () => DateTime.Now;

    private DateOnly Today => DateOnly.FromDateTime(Now());

    public bool IsCoach => _session.IsCoach;
    public bool IsAthlete => _session.Role == UserRole.Athlete;

    // ---------------- the greeting ----------------

    /// <summary>«Καλημέρα, Γιώργο» (in the vocative), «Καλησπέρα» from noon.</summary>
    public string Greeting
    {
        get
        {
            var hello = Now().Hour is >= 4 and < 12 ? "Καλημέρα" : "Καλησπέρα";
            var first = (_session.DisplayName ?? string.Empty).Trim().Split(' ')[0];
            return first.Length == 0 ? hello : $"{hello}, {AthloTrack.Core.Text.GreekVocative.Of(first)}";
        }
    }

    /// <summary>«Πέμπτη 17/12».</summary>
    public string DateText => $"{Days[(int)Today.DayOfWeek]} {Ddmm(Today)}";

    private static string Ddmm(DateOnly d) => d.ToString("dd/MM", CultureInfo.InvariantCulture);

    // ---------------- the coach's counters ----------------

    [ObservableProperty]
    public partial int TodayCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOverdue))]
    public partial int OverdueCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingForms))]
    public partial int PendingFormsCount { get; set; }

    public bool HasOverdue => OverdueCount > 0;
    public bool HasPendingForms => PendingFormsCount > 0;

    /// <summary>Open Προπονήσεις on one of its chips.</summary>
    public event Action<WorkoutFilter>? OpenWorkoutsRequested;

    /// <summary>Open Έντυπα.</summary>
    public event Action? OpenFormsRequested;

    [RelayCommand]
    private void ShowToday() => OpenWorkoutsRequested?.Invoke(WorkoutFilter.Today);

    [RelayCommand]
    private void ShowOverdue() => OpenWorkoutsRequested?.Invoke(WorkoutFilter.Open);

    [RelayCommand]
    private void ShowAllWorkouts() => OpenWorkoutsRequested?.Invoke(WorkoutFilter.All);

    [RelayCommand]
    private void ShowAllForms() => OpenFormsRequested?.Invoke();

    // ---------------- Σήμερα, or the next day with workouts (coach) ----------------

    public ObservableCollection<RecentRow> DayRows { get; } = new();

    /// <summary>«Σήμερα», «Αύριο», «Επόμενες: Δευτέρα 21/12».</summary>
    [ObservableProperty]
    public partial string DayTitle { get; set; } = "Σήμερα";

    /// <summary>«Καμία προπόνηση σήμερα», above the next day's.</summary>
    [ObservableProperty]
    public partial string? DayNote { get; set; }

    /// <summary>Coach: the day's section shows (once loaded).</summary>
    public bool ShowDay => IsCoach && !ShowSkeleton;

    /// <summary>A workout was tapped: the shell opens it on the athlete's profile.</summary>
    public event Action<Guid, Guid>? OpenWorkoutRequested;

    // ---------------- Χρειάζονται προσοχή ----------------

    private List<RecentRow> _attention = [];
    private bool _allAttention;

    /// <summary>The first <see cref="Rows"/>, or all after «Εμφάνιση όλων».</summary>
    public IReadOnlyList<RecentRow> AttentionRows => _allAttention ? _attention : _attention.Take(Rows).ToList();

    public bool HasAttention => _attention.Count > 0 && !ShowSkeleton;
    public bool HasMoreAttention => !_allAttention && _attention.Count > Rows;
    public string MoreAttentionText => $"Εμφάνιση όλων ({_attention.Count})";

    [RelayCommand]
    private void ShowAllAttention()
    {
        _allAttention = true;
        OnAttentionChanged();
    }

    private void OnAttentionChanged()
    {
        OnPropertyChanged(nameof(AttentionRows));
        OnPropertyChanged(nameof(HasAttention));
        OnPropertyChanged(nameof(HasMoreAttention));
        OnPropertyChanged(nameof(MoreAttentionText));
    }

    /// <summary>A form's copy was tapped: the shell opens it.</summary>
    public event Action<Guid>? OpenFormRequested;

    [RelayCommand]
    private void OpenRow(RecentRow? row)
    {
        if (row?.FormCopyId is { } copy) OpenFormRequested?.Invoke(copy);
        else if (row?.WorkoutId is { } workout) OpenWorkoutRequested?.Invoke(row.AthleteId, workout);
    }

    /// <summary>The forms not submitted yet, with their titles.</summary>
    private IReadOnlyList<(FormAssignment Copy, string Title)> _openForms = [];

    /// <summary>Rebuilds the day and the attention list from what is loaded.</summary>
    private void ShowWorkouts()
    {
        var today = Today;
        var all = Workouts.WorkoutPrograms;
        var athletes = Workouts.AthleteRecords.ToDictionary(a => a.Id);
        string NameOf(Guid id) => athletes.TryGetValue(id, out var a) ? a.FullName : "—";

        OverdueCount = all.Count(w => w.IsOverdue);
        var planned = all.Where(w => !w.Program.IsCancelled).ToList();
        TodayCount = planned.Count(w => w.Program.TargetDate == today);

        if (IsCoach)
        {
            // Today, also what was cancelled (dimmed by its pill); or the next day that has any.
            var day = TodayCount > 0 ? today
                : planned.Where(w => w.Program.TargetDate > today).Select(w => (DateOnly?)w.Program.TargetDate).Min();
            DayRows.Clear();
            foreach (var w in all.Where(w => w.Program.TargetDate == day)
                         .OrderBy(w => w.Program.IsCancelled).ThenBy(w => w.Program.StartTime ?? TimeOnly.MaxValue).ThenBy(w => w.AthleteName))
                DayRows.Add(new RecentRow(w.AthleteName, w.HasTime ? $"{w.TimeText} · {w.Preview}" : w.Preview)
                    { AthleteId = w.Program.AthleteId, WorkoutId = w.Program.Id, Workout = w });
            DayTitle = day is not { } d || d == today ? "Σήμερα"
                : d == today.AddDays(1) ? "Αύριο" : $"{Days[(int)d.DayOfWeek]} {Ddmm(d)}";
            DayNote = day == today ? null
                : day is null ? "Καμία προπόνηση σήμερα, ούτε προγραμματισμένη." : "Καμία προπόνηση σήμερα. Οι επόμενες:";
        }

        var rows = new List<RecentRow>();
        // Unanswered workouts of the last two weeks: one row per athlete, the latest first.
        foreach (var group in all.Where(w => w.IsOverdue && w.Program.TargetDate >= today.AddDays(-AttentionDays))
                     .OrderByDescending(w => w.Program.TargetDate).GroupBy(w => w.Program.AthleteId))
        {
            var last = group.First();
            var n = group.Count();
            var date = Ddmm(last.Program.TargetDate);
            var text = n > 1 ? $"{n} ασκησιολόγια χωρίς απάντηση · τελευταίο {date}" : $"Ασκησιολόγιο {date} χωρίς απάντηση";
            rows.Add(new RecentRow(IsCoach ? last.AthleteName : text, IsCoach ? text : "Ολοκληρώθηκε ή όχι; Πάτησε για να απαντήσεις.")
                { AthleteId = group.Key, WorkoutId = last.Program.Id, IsOverdue = true });
        }
        foreach (var (copy, title) in _openForms)
            rows.Add(IsCoach
                ? new RecentRow(NameOf(copy.AthleteId), $"Δεν έχει υποβάλει το έντυπο «{title}»") { AthleteId = copy.AthleteId, FormCopyId = copy.Id }
                : new RecentRow("Έντυπο να συμπληρώσεις", title) { FormCopyId = copy.Id });
        _attention = rows;
        OnAttentionChanged();
        OnPropertyChanged(nameof(ShowNoNext));

        LoadPhotos(DayRows.Concat(rows).Where(_ => IsCoach)
            .Select(r => (athletes.GetValueOrDefault(r.AthleteId)?.ProfileImagePath, (Action<byte[]?>)(p => r.Photo = p))));
    }

    private async Task LoadFormsAsync()
    {
        if (_forms is null) return;
        try
        {
            var copiesTask = IsCoach ? _forms.GetAllAssignmentsAsync()
                : _session.ProfileId is { } me ? _forms.GetAssignmentsForAthleteAsync(me)
                : Task.FromResult<IReadOnlyList<FormAssignment>>([]);
            var formsTask = _forms.GetFormsAsync(); // an athlete gets only the ones sent to them
            var copies = await copiesTask;
            var titles = (await formsTask).ToDictionary(f => f.Id, f => f.Title);
            _openForms = copies.Where(c => !c.IsSubmitted && titles.ContainsKey(c.FormId))
                .OrderByDescending(c => c.CreatedAt).Select(c => (c, titles[c.FormId])).ToList();
            PendingFormsCount = _openForms.Count;
        }
        catch (Exception ex)
        {
            // 018 not run yet, or offline: no forms here.
            Console.WriteLine($"[AthloTrack] Πρόσφατα, forms: {ex.Message}");
        }
    }

    // ---------------- Νέα ----------------

    public ObservableCollection<AppNotification> Notifications { get; } = new();

    /// <summary>The notifications: the person's photo with a badge, their name in bold.</summary>
    public ObservableCollection<NotificationItem> NotificationItems { get; } = new();

    private bool _allNews;

    /// <summary>The first <see cref="Rows"/>, or all after «Περισσότερα».</summary>
    public IReadOnlyList<NotificationItem> NewsRows => _allNews ? NotificationItems.ToList() : NotificationItems.Take(Rows).ToList();

    public bool HasMoreNews => !_allNews && NotificationItems.Count > Rows;
    public string MoreNewsText => $"Περισσότερα ({NotificationItems.Count - Rows})";

    /// <summary>«5 νέες», «1 νέα», «Όλα ενημερωμένα».</summary>
    public string NotificationsSummary => NotificationItems.Count switch
    {
        0 => "Όλα ενημερωμένα",
        1 => "1 νέα",
        var n => $"{n} νέες",
    };

    public bool HasNotifications => NotificationItems.Count > 0;

    [RelayCommand]
    private void ShowAllNews()
    {
        _allNews = true;
        OnNotificationsChanged();
    }

    [RelayCommand]
    private Task OpenItemAsync(NotificationItem? item) => OpenNotificationAsync(item?.Notification);

    [RelayCommand]
    private Task ReadItemAsync(NotificationItem? item) => MarkReadAsync(item?.Notification);

    /// <summary>«Ανάγνωση όλων».</summary>
    [RelayCommand]
    private Task MarkAllReadAsync() => Task.WhenAll(Notifications.ToList().Select(MarkReadAsync));

    /// <summary>Rebuilds the shown list; the photos follow, one download per person.</summary>
    private void ShowNotifications(IReadOnlyList<AppNotification> unread, Func<AppNotification, (string? Name, string? PhotoPath)> person)
    {
        Notifications.Clear();
        NotificationItems.Clear();
        var photos = new List<(string?, Action<byte[]?>)>();
        foreach (var n in unread)
        {
            Notifications.Add(n);
            var (name, path) = person(n);
            var item = new NotificationItem(n, name);
            NotificationItems.Add(item);
            photos.Add((path, p => item.Photo = p));
        }
        OnNotificationsChanged();
        LoadPhotos(photos);
    }

    private void OnNotificationsChanged()
    {
        OnPropertyChanged(nameof(NewsRows));
        OnPropertyChanged(nameof(HasMoreNews));
        OnPropertyChanged(nameof(MoreNewsText));
        OnPropertyChanged(nameof(NotificationsSummary));
        OnPropertyChanged(nameof(HasNotifications));
    }

    /// <summary>A notification was tapped: the shell opens what it's about.</summary>
    public event Action<AppNotification>? OpenNotificationRequested;

    [RelayCommand]
    private async Task OpenNotificationAsync(AppNotification? notification)
    {
        if (notification is null) return;
        await MarkReadAsync(notification); // seen: it leaves the list
        OpenNotificationRequested?.Invoke(notification);
    }

    [RelayCommand]
    private async Task MarkReadAsync(AppNotification? notification)
    {
        if (notification is null) return;
        try
        {
            await _notifications.MarkReadAsync(notification.Id);
            Notifications.Remove(notification);
            foreach (var item in NotificationItems.Where(i => i.Notification == notification).ToList())
                NotificationItems.Remove(item);
            OnNotificationsChanged();
        }
        catch
        {
            // ignore — will reappear on next refresh
        }
    }

    /// <summary>One download per photo, for every row that shows it.</summary>
    private void LoadPhotos(IEnumerable<(string? Path, Action<byte[]?> Show)> rows)
    {
        foreach (var group in rows.Where(r => r.Path is not null).GroupBy(r => r.Path, r => r.Show).ToList())
            _ = LoadAsync(group.Key, group.ToList());

        async Task LoadAsync(string? path, List<Action<byte[]?>> show)
        {
            try
            {
                var photo = await _avatars.GetAsync(path);
                foreach (var s in show) s(photo);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[AthloTrack] Πρόσφατα, photo: {ex.Message}");
            }
        }
    }

    // ---------------- the athlete's coach, the push banner, loading ----------------

    /// <summary>Web: a banner offering to turn on notifications, until they're on.</summary>
    public PushPromptViewModel Push { get; }

    [ObservableProperty]
    public partial string? CoachName { get; set; }

    [ObservableProperty]
    public partial string? CoachInitial { get; set; }

    [ObservableProperty]
    public partial byte[]? CoachPhoto { get; set; }

    [ObservableProperty]
    public partial bool HasCoach { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSkeleton), nameof(ShowContent), nameof(ShowDay), nameof(HasAttention), nameof(ShowNoNext))]
    public partial bool IsLoading { get; set; }

    /// <summary>
    /// The first load is running: show placeholders shaped like the content. Later reloads keep
    /// the content and only show the loading line.
    /// </summary>
    public bool ShowSkeleton => IsLoading && !_hasLoaded;

    public bool ShowContent => !ShowSkeleton;

    /// <summary>Athlete: nothing planned, so no next-workout card.</summary>
    public bool ShowNoNext => IsAthlete && ShowContent && !Workouts.HasNext;

    private bool _hasLoaded;

    private Task LoadAsync() => LoadAsync(Workouts.LoadAsync());

    /// <summary>Everything at once; each part fails on its own (offline, the workouts still show).</summary>
    private async Task LoadAsync(Task workouts)
    {
        IsLoading = true;
        try
        {
            await Task.WhenAll(workouts, LoadFormsAsync(), LoadNewsAsync(workouts));
        }
        finally
        {
            _hasLoaded = true;
            ShowWorkouts(); // now with the forms
            IsLoading = false;
            OnPropertyChanged(nameof(Greeting));
            OnPropertyChanged(nameof(DateText));
        }
    }

    private async Task LoadNewsAsync(Task workouts)
    {
        try
        {
            if (IsAthlete && _session.ProfileId is { } athleteId)
            {
                var unreadTask = _notifications.GetUnreadForAthleteAsync(athleteId);
                var coach = _session.CoachId is { } coachId ? await _coaches.GetByIdAsync(coachId) : null;
                if (coach is not null)
                {
                    CoachName = coach.FullName;
                    CoachInitial = coach.FullName.Length > 0 ? coach.FullName[..1].ToUpperInvariant() : "?";
                    HasCoach = true;
                    LoadPhotos([(coach.ProfileImagePath, p => CoachPhoto = p)]);
                }
                // An athlete's notifications come from their coach.
                ShowNotifications(await unreadTask, _ => (coach?.FullName, coach?.ProfileImagePath));
            }
            else if (IsCoach)
            {
                var unread = await _notifications.GetUnreadForCoachAsync();
                await workouts; // the athletes' names and photos come with them
                var athletes = Workouts.AthleteRecords.ToDictionary(a => a.Id);
                ShowNotifications(unread, n => athletes.TryGetValue(n.AthleteId, out var a) ? (a.FullName, a.ProfileImagePath) : (null, null));
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AthloTrack] Πρόσφατα, news: {ex.Message}");
        }
    }
}

/// <summary>A row on Πρόσφατα: a workout of the day, or something that needs attention.</summary>
public sealed partial class RecentRow(string title, string text) : ObservableObject
{
    public string Title { get; } = title;
    public string Text { get; } = text;
    public bool HasText => Text.Length > 0;
    public string Initial => Title.Length > 0 ? Title[..1].ToUpperInvariant() : "?";

    public Guid AthleteId { get; init; }
    public Guid? WorkoutId { get; init; }
    public Guid? FormCopyId { get; init; }

    /// <summary>The day's workout, for its status pill.</summary>
    public WorkoutListItemViewModel? Workout { get; init; }

    public bool IsOverdue { get; init; }
    public bool IsForm => FormCopyId is not null;

    /// <summary>The athlete's photo (coach); null shows the initial.</summary>
    [ObservableProperty]
    public partial byte[]? Photo { get; set; }
}
