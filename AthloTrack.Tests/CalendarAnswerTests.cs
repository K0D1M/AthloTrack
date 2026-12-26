using AthloTrack.Core.Models;
using AthloTrack.ViewModels;

namespace AthloTrack.Tests;

/// <summary>Ημερολόγιο: a green ✓ or red ✕ on the athlete once the workout is answered.</summary>
public sealed class CalendarAnswerTests
{
    [Fact]
    public async Task Each_entry_carries_the_athletes_answer()
    {
        var athlete = new Athlete { Id = Guid.NewGuid(), FullName = "Μαρία" };
        var athletes = new FakeAthletes();
        athletes.Items.Add(athlete);
        var workouts = new FakeWorkouts();
        var day = DateOnly.FromDateTime(DateTime.Today);
        WorkoutProgram Add(string content, Action<WorkoutProgram>? set = null)
        {
            var w = new WorkoutProgram { Id = Guid.NewGuid(), AthleteId = athlete.Id, Content = content, TargetDate = day };
            set?.Invoke(w);
            workouts.Items.Add(w);
            return w;
        }
        Add("έγινε", w => { w.AcceptedAt = DateTimeOffset.UtcNow; w.CompletedAt = DateTimeOffset.UtcNow; });
        Add("δεν έγινε", w => { w.AcceptedAt = DateTimeOffset.UtcNow; w.NotCompletedAt = DateTimeOffset.UtcNow; });
        Add("ανοιχτό");

        var vm = new CalendarViewModel(workouts, athletes, new FakeAvatars());
        await vm.LoadAsync();
        var byContent = vm.Entries.ToDictionary(e => e.Content);

        Assert.True(byContent["έγινε"].IsDone);
        Assert.Equal("Ολοκληρώθηκε", byContent["έγινε"].StatusText);
        Assert.True(byContent["δεν έγινε"].IsNotDone);
        Assert.Equal("Δεν ολοκληρώθηκε", byContent["δεν έγινε"].StatusText);
        Assert.False(byContent["ανοιχτό"].IsAnswered); // no mark until the athlete answers

        // Tapping an entry shows the whole workout; its link opens the athlete's profile at it.
        CalendarEntryViewModel? shown = null;
        vm.ShowWorkoutRequested += e => shown = e;
        (Guid Athlete, Guid? Workout)? opened = null;
        vm.OpenWorkoutRequested += (a, w) => opened = (a, w);
        vm.OpenEntryCommand.Execute(byContent["δεν έγινε"]);
        Assert.Same(byContent["δεν έγινε"], shown);
        Assert.Null(opened);
        vm.OpenInProfileCommand.Execute(shown);
        Assert.Equal((athlete.Id, workouts.Items[1].Id), opened);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_window_has_the_whole_text_and_only_the_athlete_marks_it_read(bool asAthlete)
    {
        var athlete = new Athlete { Id = Guid.NewGuid(), FullName = "Μαρία" };
        var athletes = new FakeAthletes();
        athletes.Items.Add(athlete);
        var workouts = new FakeWorkouts();
        var text = "## Ζέσταμα\n- 10 λεπτά\n" + string.Join("\n", Enumerable.Range(1, 30).Select(i => $"- **Άσκηση {i}**"));
        workouts.Items.Add(new WorkoutProgram { Id = Guid.NewGuid(), AthleteId = athlete.Id, Content = text, TargetDate = DateOnly.FromDateTime(DateTime.Today) });
        var session = asAthlete ? Sessions.Athlete(athlete.Id, Guid.NewGuid()) : Sessions.Coach(Guid.NewGuid());
        var vm = new CalendarViewModel(workouts, athletes, new FakeAvatars(), session: session);
        await vm.LoadAsync();

        var entry = vm.Entries.Single();
        Assert.Equal(text, entry.FullText);
        vm.OpenEntryCommand.Execute(entry);
        vm.OpenEntryCommand.Execute(entry); // opened again: not sent twice
        await Task.Delay(50);
        Assert.Equal(asAthlete ? 1 : 0, workouts.Read.Count);
    }

    [Theory]
    [InlineData(1, 1, "")]
    [InlineData(2, 2, "")]
    [InlineData(3, 2, "+1")] // «+1» goes in the cell corner, by the day number
    [InlineData(5, 2, "+3")]
    public void A_crowded_day_shows_two_avatars_and_the_rest_as_a_count(int workouts, int avatars, string more)
    {
        var day = DateOnly.FromDateTime(DateTime.Today);
        var entries = Enumerable.Range(0, workouts).Select(i => new CalendarEntryViewModel(day, $"Α{i}", "x")).ToList();

        var cell = new CalendarDayViewModel(day, isCurrentMonth: true, isToday: true, entries);

        Assert.Equal(avatars, cell.Avatars.Count);
        Assert.Equal(more, cell.HasMore ? cell.MoreText : "");
    }
}
