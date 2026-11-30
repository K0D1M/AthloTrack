using System;
using AthloTrack.Core.Auth;
using AthloTrack.Core.Data;

namespace AthloTrack.ViewModels;

/// <summary>Creates an <see cref="AthleteProfileViewModel"/> for a specific athlete id at runtime.</summary>
public sealed class AthleteProfileViewModelFactory
{
    private readonly IAthleteRepository _athletes;
    private readonly IMeasurementRepository _measurements;
    private readonly IWorkoutRepository _workouts;
    private readonly SessionState _session;
    private readonly IAvatarService _avatars;
    private readonly CurrentUserViewModel _currentUser;
    private readonly AthloTrack.Services.WorkoutAnswerSettings _answerSettings;
    private readonly IMeasurementFieldRepository _fields;
    private readonly IFormRepository _forms;
    private readonly IAthleteFileRepository _files;

    public AthleteProfileViewModelFactory(
        IAthleteRepository athletes,
        IMeasurementRepository measurements,
        IWorkoutRepository workouts,
        SessionState session,
        IAvatarService avatars,
        CurrentUserViewModel currentUser,
        AthloTrack.Services.WorkoutAnswerSettings answerSettings,
        IMeasurementFieldRepository fields,
        IFormRepository forms,
        IAthleteFileRepository files)
    {
        _files = files;
        _forms = forms;
        _answerSettings = answerSettings;
        _fields = fields;
        _athletes = athletes;
        _measurements = measurements;
        _workouts = workouts;
        _session = session;
        _avatars = avatars;
        _currentUser = currentUser;
    }

    /// <param name="focusWorkoutId">Opened from a notification: show this workout.</param>
    /// <param name="focusMeasurementId">Opened from Ημερολόγιο: show this measurement.</param>
    /// <param name="focusFileId">Opened from a «νέο αρχείο» notification: open this file.</param>
    public AthleteProfileViewModel Create(Guid athleteId, Guid? focusWorkoutId = null, Guid? focusMeasurementId = null,
        Guid? focusFileId = null) =>
        new(athleteId, _athletes, _measurements, _workouts, _session, _avatars, _currentUser, _answerSettings, focusWorkoutId, _fields, _forms,
            focusMeasurementId, _files, focusFileId);
}
