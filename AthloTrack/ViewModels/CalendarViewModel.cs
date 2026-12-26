using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using AthloTrack.Core.Auth;
using AthloTrack.Core.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AthloTrack.ViewModels;

/// <summary>
/// Ημερολόγιο — month grid with athlete photos on workout days and a ruler on measurement days,
/// plus an agenda list.
/// </summary>
public partial class CalendarViewModel : ViewModelBase, IRefreshable
{
    /// <summary>Pull down / ⟳: reload in place (a load already running covers it).</summary>
    public Task RefreshAsync() => IsLoading ? Task.CompletedTask : LoadAsync();

    private readonly IWorkoutRepository _workouts;
    private readonly IAthleteRepository _athletes;
    private readonly IAvatarService _avatars;
    private readonly IMeasurementRepository? _measurements;
    private readonly IMeasurementFieldRepository? _fields;
    private readonly SessionState? _session;
    private readonly CultureInfo _greek = CultureInfo.GetCultureInfo("el-GR");

    private DateOnly _month = FirstOfMonth(DateOnly.FromDateTime(DateTime.Today));

    public CalendarViewModel(IWorkoutRepository workouts, IAthleteRepository athletes, IAvatarService avatars,
        IMeasurementRepository? measurements = null, IMeasurementFieldRepository? fields = null,
        SessionState? session = null)
    {
        _session = session;
        _workouts = workouts;
        _athletes = athletes;
        _avatars = avatars;
        _measurements = measurements;
        _fields = fields;

        // Monday-first short day names: Δε Τρ Τε Πε Πα Σα Κυ.
        var names = _greek.DateTimeFormat.ShortestDayNames;
        WeekdayNames = Enumerable.Range(1, 7).Select(i => names[i % 7]).ToArray();

        _ = LoadAsync();
    }

    /// <summary>Every workout program, oldest first (the WinUI head lists these directly).</summary>
    public ObservableCollection<CalendarEntryViewModel> Entries { get; } = new();

    /// <summary>Every measurement, oldest first (by date, then by when it was added).</summary>
    public ObservableCollection<CalendarEntryViewModel> MeasurementEntries { get; } = new();

    /// <summary>The 42 cells (6 weeks) of the displayed month, Monday first.</summary>
    public ObservableCollection<CalendarDayViewModel> Days { get; } = new();

    /// <summary>The agenda under the grid: the selected day, or the whole month.</summary>
    public ObservableCollection<CalendarEntryViewModel> AgendaEntries { get; } = new();

    public string[] WeekdayNames { get; }

    [ObservableProperty]
    public partial string MonthTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AgendaTitle { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSkeleton), nameof(HasNoAgendaEntries))]
    public partial bool IsLoading { get; set; }

    /// <summary>
    /// The first load is running: show placeholders shaped like the content. Later reloads keep
    /// the content and only show the loading line.
    /// </summary>
    public bool ShowSkeleton => IsLoading && !_hasLoaded;

    private bool _hasLoaded;

    public bool HasNoAgendaEntries => !IsLoading && AgendaEntries.Count == 0;

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    private CalendarDayViewModel? _selectedDay;

    /// <summary>A workout was tapped: the shell shows all of it in a window.</summary>
    public event Action<CalendarEntryViewModel>? ShowWorkoutRequested;

    /// <summary>
    /// «Άνοιγμα στο προφίλ» in that window: the shell opens the athlete's profile at the workout
    /// (its month and week open, scrolled to it and tinted for a moment), to answer or edit it.
    /// </summary>
    public event Action<Guid, Guid?>? OpenWorkoutRequested;

    /// <summary>A measurement was tapped: the shell opens the athlete's profile at it.</summary>
    public event Action<Guid, Guid>? OpenMeasurementRequested;

    [RelayCommand]
    private void PreviousMonth() => ShowMonth(_month.AddMonths(-1));

    [RelayCommand]
    private void NextMonth() => ShowMonth(_month.AddMonths(1));

    [RelayCommand]
    private void SelectDay(CalendarDayViewModel? day)
    {
        if (day is null) return;

        // Tapping the selected day again goes back to the whole month.
        var next = ReferenceEquals(day, _selectedDay) ? null : day;
        if (_selectedDay is not null) _selectedDay.IsSelected = false;
        _selectedDay = next;
        if (next is not null) next.IsSelected = true;

        // A day from the neighbouring month switches to that month.
        if (next is not null && !next.IsCurrentMonth)
        {
            ShowMonth(FirstOfMonth(next.Date), next.Date);
            return;
        }

        RefreshAgenda();
    }

    [RelayCommand]
    private void OpenEntry(CalendarEntryViewModel? entry)
    {
        if (entry is null || entry.AthleteId == Guid.Empty) return;
        if (entry.MeasurementId is { } measurementId)
            OpenMeasurementRequested?.Invoke(entry.AthleteId, measurementId);
        else
        {
            ShowWorkoutRequested?.Invoke(entry);
            // The athlete has the whole workout on screen: the coach gets the read receipt.
            if (_session?.Role == UserRole.Athlete && !entry.IsRead && entry.WorkoutId is { } id)
            {
                entry.IsRead = true;
                _ = AthleteProfileViewModel.MarkWorkoutReadAsync(_workouts, id);
            }
        }
    }

    [RelayCommand]
    private void OpenInProfile(CalendarEntryViewModel? entry)
    {
        if (entry is { IsWorkout: true }) OpenWorkoutRequested?.Invoke(entry.AthleteId, entry.WorkoutId);
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            // The lists don't depend on each other: asked for at once (one wait instead of three).
            var athletesTask = _athletes.GetAllAsync();
            var programsTask = _workouts.GetAllAsync();
            var measurementsTask = FetchMeasurementsAsync();
            var athletes = await athletesTask;
            var byId = athletes.ToDictionary(a => a.Id);

            var programs = await programsTask;
            Entries.Clear();
            // Within a day: timed workouts first, by time.
            foreach (var p in programs.OrderBy(p => p.TargetDate).ThenBy(p => p.StartTime ?? TimeOnly.MaxValue))
            {
                byId.TryGetValue(p.AthleteId, out var athlete);
                Entries.Add(new CalendarEntryViewModel(
                    p.TargetDate, p.AthleteId, athlete?.FullName ?? "—", athlete?.ProfileImagePath,
                    AthloTrack.Core.Workouts.WorkoutMarkup.PlainPreview(p.Content), p.StartTime,
                    completed: p.IsCompleted ? true : p.IsNotCompleted ? false : null, workoutId: p.Id)
                    { FullText = p.Content, IsRead = p.IsRead });
            }

            ShowMeasurements(await measurementsTask, byId);

            // A reload (back from a workout) keeps the month and the day that were shown.
            ShowMonth(_month, _selectedDay?.Date);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            _hasLoaded = true;
            IsLoading = false;
        }

        // Photos last: one download per athlete, shared by all of their entries, all at once.
        await Task.WhenAll(Entries.Concat(MeasurementEntries).Where(e => e.ProfileImagePath is not null)
            .GroupBy(e => e.ProfileImagePath)
            .Select(async group =>
            {
                var photo = await _avatars.GetAsync(group.Key);
                foreach (var entry in group) entry.Photo = photo;
            }));
    }

    /// <summary>The measurements and, when they have custom values, the fields' names. Never throws.</summary>
    private async Task<(System.Collections.Generic.IReadOnlyList<AthloTrack.Core.Models.Measurement> Items,
        System.Collections.Generic.IReadOnlyList<AthloTrack.Core.Models.MeasurementField> Fields)> FetchMeasurementsAsync()
    {
        if (_measurements is null) return ([], []);

        System.Collections.Generic.IReadOnlyList<AthloTrack.Core.Models.Measurement> measurements;
        try
        {
            measurements = await _measurements.GetAllAsync();
        }
        catch (Exception ex)
        {
            // 021 not run yet, or offline: the workouts still show.
            Console.WriteLine($"[AthloTrack] calendar measurements failed to load: {ex.Message}");
            return ([], []);
        }

        System.Collections.Generic.IReadOnlyList<AthloTrack.Core.Models.MeasurementField> fields = [];
        if (_fields is not null && measurements.Any(m => m.Extra.Count > 0))
        {
            try { fields = await _fields.GetAllAsync(); }
            catch (Exception ex) { Console.WriteLine($"[AthloTrack] measurement fields failed to load: {ex.Message}"); }
        }
        return (measurements, fields);
    }

    private void ShowMeasurements((System.Collections.Generic.IReadOnlyList<AthloTrack.Core.Models.Measurement> Items,
        System.Collections.Generic.IReadOnlyList<AthloTrack.Core.Models.MeasurementField> Fields) loaded,
        Dictionary<Guid, AthloTrack.Core.Models.Athlete> athletes)
    {
        MeasurementEntries.Clear();
        var (measurements, fields) = loaded;
        foreach (var m in measurements.OrderBy(m => m.MeasuredAt).ThenBy(m => m.CreatedAt))
        {
            athletes.TryGetValue(m.AthleteId, out var athlete);
            MeasurementEntries.Add(CalendarEntryViewModel.ForMeasurement(
                m.MeasuredAt, m.AthleteId, athlete?.FullName ?? "—", athlete?.ProfileImagePath,
                m.Id, m.DisplayTitle, Summary(m, fields)));
        }
    }

    /// <summary>«57.6 kg · Fat Mass/WT 20.4 · Απόσταση: 2450 m», or the notes when there are no values.</summary>
    public static string Summary(AthloTrack.Core.Models.Measurement m,
        System.Collections.Generic.IReadOnlyList<AthloTrack.Core.Models.MeasurementField> fields)
    {
        var bits = new List<string>();
        if (m.WeightKg is { } w) bits.Add($"{w} kg");
        if (m.FatMassWt is { } fm) bits.Add($"Fat Mass/WT {fm}");
        if (m.FatHgt is { } fh) bits.Add($"fat/hgt {fh}");
        bits.AddRange(AthleteProfileViewModel.ExtraLinesFor(m, fields));
        if (bits.Count == 0 && m.HasNotes) return AthloTrack.Core.Workouts.WorkoutMarkup.PlainPreview(m.Notes!);
        return string.Join(" · ", bits);
    }

    private void ShowMonth(DateOnly month, DateOnly? select = null)
    {
        _month = FirstOfMonth(month);
        MonthTitle = Capitalize(_month.ToString("MMMM yyyy", _greek));

        var today = DateOnly.FromDateTime(DateTime.Today);
        var offset = ((int)_month.DayOfWeek + 6) % 7; // Monday = 0
        var start = _month.AddDays(-offset);
        var byDate = Entries.GroupBy(e => e.Date).ToDictionary(g => g.Key, g => (IReadOnlyList<CalendarEntryViewModel>)g.ToList());
        var measuresByDate = MeasurementEntries.GroupBy(e => e.Date).ToDictionary(g => g.Key, g => (IReadOnlyList<CalendarEntryViewModel>)g.ToList());

        _selectedDay = null;
        Days.Clear();
        for (var i = 0; i < 42; i++)
        {
            var date = start.AddDays(i);
            var entries = byDate.TryGetValue(date, out var list) ? list : Array.Empty<CalendarEntryViewModel>();
            var measures = measuresByDate.TryGetValue(date, out var mlist) ? mlist : null;
            var day = new CalendarDayViewModel(date, date.Month == _month.Month, date == today, entries, measures);
            if (select == date)
            {
                day.IsSelected = true;
                _selectedDay = day;
            }
            Days.Add(day);
        }

        RefreshAgenda();
    }

    private void RefreshAgenda()
    {
        IEnumerable<CalendarEntryViewModel> items;
        if (_selectedDay is { } day)
        {
            AgendaTitle = Capitalize(day.Date.ToString("dddd d MMMM", _greek));
            items = day.AllEntries;
        }
        else
        {
            bool InMonth(CalendarEntryViewModel e) => e.Date.Year == _month.Year && e.Date.Month == _month.Month;
            var measures = MeasurementEntries.Where(InMonth).ToList();
            AgendaTitle = measures.Count > 0 ? $"Προπονήσεις και μετρήσεις — {MonthTitle}" : $"Προπονήσεις — {MonthTitle}";
            // Each day: its workouts, then its measurements.
            items = Entries.Where(InMonth).Concat(measures).OrderBy(e => e.Date).ThenBy(e => e.IsMeasurement);
        }

        AgendaEntries.Clear();
        foreach (var e in items) AgendaEntries.Add(e);
        OnPropertyChanged(nameof(HasNoAgendaEntries));
    }

    private static DateOnly FirstOfMonth(DateOnly d) => new(d.Year, d.Month, 1);

    private string Capitalize(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], _greek) + s.Substring(1);
}
