using System;

namespace AthloTrack.Services;

/// <summary>An athlete just answered «Ολοκληρώθηκε»: the shell draws a ✓ over the page.</summary>
public static class WorkoutDone
{
    public static event Action? Completed;

    public static void Raise() => Completed?.Invoke();
}
