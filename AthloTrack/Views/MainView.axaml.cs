
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AthloTrack.Core.Models;
using AthloTrack.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;

namespace AthloTrack.Views;

/// <summary>
/// The signed-in shell: top bar (Up arrow, title, own photo), the current page, and the bottom bar
/// with the sections of the user's role (coaches and athletes: Πρόσφατα … Ρυθμίσεις; admins: the
/// «Διαχείριση» dashboard). Sub-pages remember how to go back; the Up arrow and Android's back
/// button/gesture use that.
/// </summary>
public partial class MainView : ContentPage
{
    // Back from another tab leads to the first one; Ρυθμίσεις is the last.
    private const int HomeTab = 0;

    /// <summary>A bottom-bar section: label, icons (filled when selected), and its root page.</summary>
    private sealed record Tab(string Title, string OutlineIcon, string FilledIcon, Type RootType,
        Func<ViewModelBase> Create, bool StrokedOutline = false);

    private readonly Tab[] _tabs;
    private readonly bool _isAdmin;

    private int SettingsTab => _tabs.Length - 1;

    /// <summary>Where back goes from the page shown now; null on a section's root page.</summary>
    private Action? _back;

    private TopLevel? _topLevel;

    public MainView()
    {
        InitializeComponent();
        TopAvatar.DataContext = Resolve<CurrentUserViewModel>();

        _isAdmin = Resolve<AthloTrack.Core.Auth.SessionState>().IsAdmin;
        _tabs = _isAdmin ? AdminTabs() : MemberTabs();
        foreach (var tab in _tabs) TabBar.Items.Add(BuildTabItem(tab));
        TabBar.SelectedIndex = HomeTab;

        _offline = Resolve<AthloTrack.Core.Offline.OfflineState>();
        _offlineRetry = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _offlineRetry.Tick += (_, _) => RetryOnline();
    }

    // ---- «Χωρίς σύνδεση» (Android keeps copies of Προπονήσεις and Ημερολόγιο) ----

    private readonly AthloTrack.Core.Offline.OfflineState _offline;

    /// <summary>While offline, the page on screen tries again now and then (and sends queued answers).</summary>
    private readonly Avalonia.Threading.DispatcherTimer _offlineRetry;

    private string? _notice;

    private void OnOfflineChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(ShowOffline);

    private void OnReconnected() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        ShowOffline();
        // Back online: the page shows the server's data again (and the answers that were sent).
        if (ContentPage.Content is IRefreshable page) _ = page.RefreshAsync();
    });

    private void OnOfflineNotice(string message) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        _notice = message;
        ShowOffline();
        Avalonia.Threading.DispatcherTimer.RunOnce(() => { _notice = null; ShowOffline(); }, TimeSpan.FromSeconds(10));
    });

    private void ShowOffline()
    {
        if (_offline.IsOffline)
        {
            OfflineTitle.Text = "Χωρίς σύνδεση";
            var saved = _offline.SavedAt is { } at ? $"Αποθηκευμένα από {at.ToLocalTime():dd/MM HH:mm}." : "Αποθηκευμένα δεδομένα.";
            OfflineText.Text = _offline.PendingAnswers > 0
                ? $"{saved} Οι απαντήσεις σου θα σταλούν μόλις συνδεθείς."
                : saved;
            OfflineBanner.IsVisible = true;
            _offlineRetry.Start();
        }
        else if (_notice is not null)
        {
            OfflineTitle.Text = "Μια απάντηση δεν στάλθηκε";
            OfflineText.Text = _notice;
            OfflineBanner.IsVisible = true;
            _offlineRetry.Stop();
        }
        else
        {
            OfflineBanner.IsVisible = false;
            _offlineRetry.Stop();
        }
    }

    private void RetryOnline()
    {
        if (!_offline.IsOffline) return;
        if (ContentPage.Content is IRefreshable page) _ = page.RefreshAsync();
    }

    // Coaches and athletes. NotificationNavigation.WorkoutsSection relies on Προπονήσεις being 2.
    private Tab[] MemberTabs() =>
    [
        new("Πρόσφατα", "TabRecentOutline", "TabRecentFilled", typeof(RecentViewModel), CreateRecentPage),
        new("Αθλητές", "TabAthletesOutline", "TabAthletesFilled", typeof(AthletesViewModel), CreateAthletesPage),
        // No outline dumbbell in MDI: the same shape, stroked instead of filled.
        new("Προπονήσεις", "DumbbellIcon", "DumbbellIcon", typeof(WorkoutsViewModel), CreateWorkoutsPage,
            StrokedOutline: true),
        new("Ημερολόγιο", "TabCalendarOutline", "TabCalendarFilled", typeof(CalendarViewModel), CreateCalendarPage),
        new("Ρυθμίσεις", "TabSettingsOutline", "TabSettingsFilled", typeof(SettingsViewModel), CreateSettingsPage),
    ];

    // Administrators: the «Διαχείριση» dashboard.
    private Tab[] AdminTabs() =>
    [
        new("Επισκόπηση", "TabOverviewOutline", "TabOverviewFilled", typeof(AdminOverviewViewModel), CreateAdminOverview),
        new("Προπονητές", "TabCoachesOutline", "TabCoachesFilled", typeof(AdminCoachesViewModel), Resolve<AdminCoachesViewModel>),
        new("Αθλητές", "TabPeopleOutline", "TabPeopleFilled", typeof(AdminAthletesViewModel), Resolve<AdminAthletesViewModel>),
        new("Ειδοποιήσεις", "TabPushOutline", "TabPushFilled", typeof(AdminPushViewModel), Resolve<AdminPushViewModel>),
        new("Ρυθμίσεις", "TabSettingsOutline", "TabSettingsFilled", typeof(SettingsViewModel), CreateSettingsPage),
    ];

    /// <summary>A bottom-bar button: the outline and filled icons (styles show one), and the label.</summary>
    private static ListBoxItem BuildTabItem(Tab tab)
    {
        static Avalonia.Media.Geometry Icon(string key) =>
            (Avalonia.Media.Geometry)Application.Current!.FindResource(key)!;

        Control outline = tab.StrokedOutline
            ? new Avalonia.Controls.Shapes.Path
            {
                Data = Icon(tab.OutlineIcon),
                Stretch = Avalonia.Media.Stretch.Uniform,
                StrokeThickness = 1.5,
                StrokeJoin = Avalonia.Media.PenLineJoin.Round,
                Margin = new Thickness(1),
                [!Avalonia.Controls.Shapes.Shape.StrokeProperty] = new Avalonia.Data.Binding("Foreground")
                {
                    RelativeSource = new Avalonia.Data.RelativeSource(Avalonia.Data.RelativeSourceMode.FindAncestor)
                    {
                        AncestorType = typeof(ListBoxItem),
                    },
                },
            }
            : new PathIcon { Data = Icon(tab.OutlineIcon) };
        outline.Classes.Add("outline");
        var filled = new PathIcon { Data = Icon(tab.FilledIcon) };
        filled.Classes.Add("filled");

        var pill = new Border
        {
            Child = new Panel
            {
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Children = { outline, filled },
            },
        };
        pill.Classes.Add("pill");

        return new ListBoxItem
        {
            Content = new StackPanel { Children = { pill, new TextBlock { Text = tab.Title } } },
        };
    }

    private int TabOf<T>() => Array.FindIndex(_tabs, t => t.RootType == typeof(T));

    /// <summary>Whether back stays inside the app (a sub-page, or a section other than the first).</summary>
    public bool CanGoBack => _back is not null || TabBar.SelectedIndex != HomeTab;

    // Ρυθμίσεις: the signed-in user (coach or athlete) changes their own photo.
    private async void OnChangeOwnPhoto(object? sender, RoutedEventArgs e)
    {
        var user = Resolve<CurrentUserViewModel>();
        try
        {
            var picked = await AthloTrack.Services.PhotoPicker.PickAvatarAsync(this);
            if (picked is null) return;
            if (picked.Jpeg is null)
            {
                user.ErrorMessage = picked.Error;
                return;
            }
            await user.UploadPhotoAsync(picked.Jpeg, AthloTrack.Services.PhotoProcessor.ContentType);
        }
        catch (Exception ex)
        {
            // async void: an escaped exception would take the app down.
            user.ErrorMessage = $"Η φωτογραφία δεν αποθηκεύτηκε: {ex.Message}";
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        UpdatePage(TabBar.SelectedIndex);

        // Android's back button and back gesture (Avalonia raises this from the activity's
        // OnBackPressedDispatcher). Unhandled, Android does its default: the app goes to the background.
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is not null) _topLevel.BackRequested += OnBackRequested;

        // While typing, the tab bar steps aside: the keyboard leaves little room (the app ends
        // above it, App.OnInputPaneChanged).
        _inputPane = _topLevel?.InputPane;
        if (_inputPane is not null) _inputPane.StateChanged += OnInputPaneChanged;

        AthloTrack.Services.PhotoPreview.Requested += ShowPhoto;

        // A tapped phone notification opens its section (see MainActivity).
        AthloTrack.Services.NotificationNavigation.Requested += ApplyPendingSection;
        ApplyPendingSection();

        // «Νέα έκδοση» (Android): links open in the browser; checked at every start and on
        // return to the app (at most every 30 minutes).
        var launcher = _topLevel?.Launcher;
        if (launcher is not null)
            AthloTrack.Services.UpdateChecker.Opener = url => launcher.LaunchUriAsync(new Uri(url));
        _activatable = Avalonia.Application.Current?.TryGetFeature(typeof(Avalonia.Controls.ApplicationLifetimes.IActivatableLifetime))
            as Avalonia.Controls.ApplicationLifetimes.IActivatableLifetime;
        if (_activatable is not null) _activatable.Activated += OnAppActivated;
        _ = CheckForUpdateAsync();

        _offline.Changed += OnOfflineChanged;
        _offline.Reconnected += OnReconnected;
        _offline.Notice += OnOfflineNotice;
        ShowOffline();

        // Windows over the app open here, under the PIN lock; then «Τι νέο υπάρχει» after an update.
        Controls.OverlayDialog.Host = DialogLayer;
        AthloTrack.Services.WorkoutDone.Completed += DrawCheck;
        Avalonia.Threading.Dispatcher.UIThread.Post(ShowWhatsNew, Avalonia.Threading.DispatcherPriority.Background);
    }

    /// <summary>«Τι νέο υπάρχει»: the releases since the version used before; nothing new, no window.</summary>
    private void ShowWhatsNew()
    {
        if (_isAdmin) return; // the changelog is the coaches' and athletes' app
        var releases = AthloTrack.Services.WhatsNew.TakePending(
            Resolve<AthloTrack.Core.Auth.IAppPreferences>(), AppInfo.Version, AthloTrack.Services.WhatsNew.LoadBuiltIn());
        if (releases.Count == 0) return;
        Controls.OverlayDialog.Show(this, "Τι νέο υπάρχει",
            new Controls.WorkoutText { Text = AthloTrack.Services.WhatsNew.ToMarkup(releases) });
    }

    private Avalonia.Controls.ApplicationLifetimes.IActivatableLifetime? _activatable;

    private void OnAppActivated(object? sender, Avalonia.Controls.ApplicationLifetimes.ActivatedEventArgs e)
    {
        if (e.Kind != Avalonia.Controls.ApplicationLifetimes.ActivationKind.Background) return;
        _ = CheckForUpdateAsync();
        RetryOnline(); // back to the app: maybe there's signal again
    }

    private Avalonia.Controls.Platform.IInputPane? _inputPane;

    private void OnInputPaneChanged(object? sender, Avalonia.Controls.Platform.InputPaneStateEventArgs e) =>
        BottomBar.IsVisible = e.NewState != Avalonia.Controls.Platform.InputPaneState.Open;

    private AthloTrack.Services.UpdateInfo? _update;

    private async System.Threading.Tasks.Task CheckForUpdateAsync()
    {
        if (!AthloTrack.Services.UpdateChecker.IsSupported) return;
        var prefs = Resolve<AthloTrack.Core.Auth.IAppPreferences>();
        var update = await AthloTrack.Services.UpdateChecker.CheckAutoAsync(prefs, DateTimeOffset.UtcNow);
        if (update is null) return;
        _update = update;
        UpdateBannerText.Text = $"Η έκδοση {_update.Version} είναι διαθέσιμη (έχεις την {AppInfo.Version}).";
        UpdateBanner.IsVisible = true;
    }

    private void OnUpdateDownload(object? sender, RoutedEventArgs e)
    {
        if (_update is { } update) _ = AthloTrack.Services.UpdateChecker.OpenAsync(update);
    }

    private void OnUpdateLater(object? sender, RoutedEventArgs e)
    {
        if (_update is { } update)
            AthloTrack.Services.UpdateChecker.Dismiss(Resolve<AthloTrack.Core.Auth.IAppPreferences>(), update);
        UpdateBanner.IsVisible = false;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        AthloTrack.Services.NotificationNavigation.Requested -= ApplyPendingSection;
        AthloTrack.Services.PhotoPreview.Requested -= ShowPhoto;
        AthloTrack.Services.WorkoutDone.Completed -= DrawCheck;
        if (_topLevel is not null) _topLevel.BackRequested -= OnBackRequested;
        if (_inputPane is not null) _inputPane.StateChanged -= OnInputPaneChanged;
        _inputPane = null;
        if (_activatable is not null) _activatable.Activated -= OnAppActivated;
        _activatable = null;
        _topLevel = null;
        _offline.Changed -= OnOfflineChanged;
        _offline.Reconnected -= OnReconnected;
        _offline.Notice -= OnOfflineNotice;
        _offlineRetry.Stop();
        Controls.OverlayDialog.CloseOpen(); // e.g. signed out with a window open
        if (Controls.OverlayDialog.Host == DialogLayer) Controls.OverlayDialog.Host = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void DrawCheck() => Controls.DrawnCheck.Play(DialogLayer);

    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        // The PIN keypad is over the app: back cancels a Ρυθμίσεις prompt, and never gets past
        // the lock (left unhandled, Android sends the app to the background).
        if (App.Instance is { IsPinPadShowing: true } app)
        {
            e.Handled = app.TryCancelPinPad();
            return;
        }

        if (Controls.OverlayDialog.CloseOpen())
        {
            e.Handled = true; // «Εμφάνιση ολόκληρου», «Τι νέο υπάρχει»
        }
        else if (PhotoOverlay.IsVisible)
        {
            HidePhoto();
            e.Handled = true;
        }
        else if (CurrentPageHandledBack())
        {
            e.Handled = true;
        }
        else if (_back is not null)
        {
            GoBack();
            e.Handled = true;
        }
        else if (TabBar.SelectedIndex != HomeTab)
        {
            TabBar.SelectedIndex = HomeTab; // like native apps with a bottom bar: back leads home first
            e.Handled = true;
        }
    }

    /// <summary>A tapped photo, as large as fits (most of the width, part of the height).</summary>
    private void ShowPhoto(byte[] photo)
    {
        if (Controls.Avatar.ToBitmap(photo) is not { } bitmap) return;
        PhotoImage.Source = bitmap;
        PhotoFrame.MaxWidth = Math.Max(120, Bounds.Width * 0.9);
        PhotoFrame.MaxHeight = Math.Max(120, Bounds.Height * 0.7);
        PhotoOverlay.IsVisible = true;
        Motion.FadeIn(PhotoOverlay);
        Motion.PopIn(PhotoFrame);
    }

    private void HidePhoto()
    {
        PhotoOverlay.IsVisible = false;
        PhotoImage.Source = null;
    }

    private void OnPhotoOverlayTapped(object? sender, Avalonia.Input.TappedEventArgs e) => HidePhoto();

    /// <summary>⟳: reload the page in place; its progress line shows while it loads.</summary>
    private async void OnRefreshClick(object? sender, RoutedEventArgs e)
    {
        if (ContentPage.Content is not IRefreshable page || !RefreshButton.IsEnabled) return;
        RefreshButton.IsEnabled = false;
        try
        {
            await page.RefreshAsync();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AthloTrack] Refresh failed: {ex.Message}");
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }

    private void OnBackClick(object? sender, RoutedEventArgs e)
    {
        if (!CurrentPageHandledBack()) GoBack();
    }

    /// <summary>Lets the page on screen use the back first (e.g. the profile closes its "+" menu).</summary>
    private bool CurrentPageHandledBack() =>
        ContentPage.GetVisualDescendants().OfType<IHandlesBack>().FirstOrDefault()?.TryHandleBack() == true;

    /// <summary>Leaves the current sub-page. Editors are left as they are (a workout draft stays saved).</summary>
    private void GoBack()
    {
        _goingBack = true;
        try
        {
            _back?.Invoke();
        }
        finally
        {
            _goingBack = false;
        }
    }

    private bool _goingBack;
    private int _shownTab = -1;

    private void OnAvatarClick(object? sender, RoutedEventArgs e)
    {
        if (TabBar.SelectedIndex != SettingsTab) TabBar.SelectedIndex = SettingsTab;
        else if (_back is not null) UpdatePage(SettingsTab);
    }

    private void OnOpenAbout(object? sender, RoutedEventArgs e) =>
        Show(Resolve<AboutViewModel>(), "Σχετικά", back: () => UpdatePage(SettingsTab));

    private void ApplyPendingSection()
    {
        if (AthloTrack.Services.NotificationNavigation.TakePending() is not { } request) return;
        if (_isAdmin) return; // an admin's pushes (tests, announcements) have no section to open
        foreach (var notificationId in request.NotificationIds) _ = MarkNotificationReadAsync(notificationId);

        // One notification: open the workout it's about. Several (a group summary): Προπονήσεις.
        if (request.NotificationIds.Count == 1)
        {
            _ = OpenNotificationTargetAsync(request.NotificationIds[0], request.Section);
            return;
        }

        ShowSection(request.Section);
    }

    private void ShowSection(int index)
    {
        if (TabBar.SelectedIndex != index)
        {
            TabBar.SelectedIndex = index; // SelectionChanged shows the page
        }
        else
        {
            UpdatePage(index); // reload it, and leave any sub-page
        }
    }

    /// <summary>A tapped push: look up its workout; without one, fall back to the section.</summary>
    private async System.Threading.Tasks.Task OpenNotificationTargetAsync(Guid notificationId, int fallbackSection)
    {
        try
        {
            var notification = await Resolve<AthloTrack.Core.Data.INotificationRepository>().GetByIdAsync(notificationId);
            if (notification?.RelatedWorkoutId is { } workoutId)
            {
                OpenWorkout(notification.AthleteId, workoutId);
                return;
            }
            if (notification?.RelatedFormAssignmentId is { } copyId)
            {
                ShowFormFill(copyId, back: GoHome);
                return;
            }
            if (notification?.RelatedAthleteFileId is { } fileId)
            {
                ShowAthleteProfile(notification.AthleteId, back: GoHome, focusFileId: fileId);
                return;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AthloTrack] Opening the tapped notification failed: {ex.Message}");
        }
        ShowSection(fallbackSection);
    }

    /// <summary>The athlete's profile, scrolled to that workout; back leads to Πρόσφατα.</summary>
    private void OpenWorkout(Guid athleteId, Guid workoutId) =>
        ShowAthleteProfile(athleteId, back: GoHome, focusWorkoutId: workoutId);

    private void GoHome()
    {
        if (TabBar.SelectedIndex != HomeTab) TabBar.SelectedIndex = HomeTab; // SelectionChanged shows it
        else UpdatePage(HomeTab);
    }

    private RecentViewModel CreateRecentPage()
    {
        var vm = Resolve<RecentViewModel>();
        vm.OpenNotificationRequested += n =>
        {
            if (n.RelatedWorkoutId is { } workoutId) OpenWorkout(n.AthleteId, workoutId);
            else if (n.RelatedFormAssignmentId is { } copyId) ShowFormFill(copyId, back: GoHome);
            else if (n.RelatedAthleteFileId is { } fileId) ShowAthleteProfile(n.AthleteId, back: GoHome, focusFileId: fileId);
        };
        vm.OpenFormRequested += copyId => ShowFormFill(copyId, back: GoHome);
        vm.OpenFormsRequested += () => ShowForms(back: GoHome);
        vm.OpenWorkoutRequested += OpenWorkout;
        vm.OpenWorkoutsRequested += filter =>
        {
            ShowSection(TabOf<WorkoutsViewModel>());
            if (ContentPage.Content is WorkoutsViewModel workouts) workouts.ShowFilter(filter);
        };
        return vm;
    }

    private void TabBar_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ContentPage != null && sender is ListBox listbox)
        {
            UpdatePage(listbox.SelectedIndex);
        }
    }

    // Re-tapping the selected section doesn't raise SelectionChanged, so from a sub-page
    // (e.g. an athlete profile) tapping "Αθλητές" would otherwise do nothing.
    private void TabBar_Tapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        var index = TabBar.SelectedIndex;
        if (index >= 0 && index < _tabs.Length &&
            (_back is not null || ContentPage.Content?.GetType() != _tabs[index].RootType))
        {
            UpdatePage(index);
        }
    }

    /// <summary>The push was tapped, so its in-app copy on Πρόσφατα has been seen too.</summary>
    private async System.Threading.Tasks.Task MarkNotificationReadAsync(Guid notificationId)
    {
        try
        {
            await Resolve<AthloTrack.Core.Data.INotificationRepository>().MarkReadAsync(notificationId);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AthloTrack] Marking the tapped notification read failed: {ex.Message}");
        }
    }

    private T Resolve<T>() where T : notnull => App.Services.GetRequiredService<T>();

    /// <summary>Shows a page, names it in the top bar, and remembers where back goes (null: a section root).</summary>
    private void Show(object page, string title, Action? back = null)
    {
        // Deeper comes from the right, back from the left; sections by their place in the bottom bar.
        var tab = TabBar.SelectedIndex;
        var direction = _shownTab < 0 ? PageDirection.None
            : _goingBack || tab < _shownTab ? PageDirection.FromLeft
            : back is not null || tab > _shownTab ? PageDirection.FromRight
            : _back is not null ? PageDirection.FromLeft
            : PageDirection.None;
        _shownTab = tab;
        _back = back;
        BackButton.IsVisible = back is not null;
        RefreshButton.IsVisible = page is IRefreshable && !OperatingSystem.IsAndroid();
        ContentPage.Content = page;
        TitleText.Text = title;
        Motion.ShowPage(ContentPage, direction);
    }

    private void UpdatePage(int index)
    {
        if (index < 0 || index >= _tabs.Length) return;
        Show(_tabs[index].Create(), _tabs[index].Title);
    }

    private AdminOverviewViewModel CreateAdminOverview()
    {
        var vm = Resolve<AdminOverviewViewModel>();
        vm.OpenCheckRequested += check =>
            Show(new AdminHealthListViewModel(check), check.Title, back: () => UpdatePage(HomeTab));
        vm.OpenAuditRequested += () =>
            Show(Resolve<AdminAuditViewModel>(), "Ιστορικό ενεργειών", back: () => UpdatePage(HomeTab));
        return vm;
    }

    private SettingsViewModel CreateSettingsPage()
    {
        var vm = Resolve<SettingsViewModel>();
        vm.LoggedOut += () => App.Instance?.NavigateToLogin();
        return vm;
    }

    private CalendarViewModel CreateCalendarPage()
    {
        var vm = Resolve<CalendarViewModel>();
        // Back returns to this calendar, at the month and day it showed, reloaded for any answer or edit.
        void Back()
        {
            Show(vm, _tabs[TabOf<CalendarViewModel>()].Title);
            _ = vm.LoadAsync();
        }
        vm.ShowWorkoutRequested += entry => Controls.CalendarWorkoutWindow.Show(this, entry, () => vm.OpenInProfileCommand.Execute(entry));
        vm.OpenWorkoutRequested += (athleteId, workoutId) => ShowAthleteProfile(athleteId, Back, focusWorkoutId: workoutId);
        vm.OpenMeasurementRequested += (athleteId, measurementId) =>
            ShowAthleteProfile(athleteId, Back, focusMeasurementId: measurementId);
        return vm;
    }

    private WorkoutsViewModel CreateWorkoutsPage()
    {
        var vm = Resolve<WorkoutsViewModel>();
        // The form returns to Προπονήσεις, re-created so the list reloads.
        void Return() => UpdatePage(TabOf<WorkoutsViewModel>());
        vm.AddWorkoutRequested += (id, name) => OnAddWorkout(id, name, Return);
        vm.EditWorkoutRequested += (w, name) => OnEditWorkout(w, name, Return);
        return vm;
    }

    private AthletesViewModel CreateAthletesPage()
    {
        var vm = Resolve<AthletesViewModel>();
        vm.OpenAthleteRequested += id => ShowAthleteProfile(id, back: ShowAthletesList);
        vm.AddAthleteRequested += OnAddAthlete;
        vm.OpenFormsRequested += () => ShowForms(back: ShowAthletesList);
        return vm;
    }

    private void ShowAthletesList()
    {
        // Re-create the athletes page so its list reloads after add/edit/delete.
        Show(CreateAthletesPage(), "Αθλητές");
    }

    /// <param name="back">Back to the page the profile was opened from (Αθλητές or Ημερολόγιο).</param>
    private void ShowAthleteProfile(Guid athleteId, Action back, Guid? focusWorkoutId = null, Guid? focusMeasurementId = null,
        Guid? focusFileId = null)
    {
        var profile = Resolve<AthleteProfileViewModelFactory>().Create(athleteId, focusWorkoutId, focusMeasurementId, focusFileId);
        void Return() => ShowAthleteProfile(athleteId, back);
        profile.AddMeasurementRequested += id => OnAddMeasurement(id, Return);
        profile.AddWorkoutRequested += (id, name) => OnAddWorkout(id, name, Return);
        profile.EditMeasurementRequested += m => OnEditMeasurement(m, Return);
        profile.EditAthleteRequested += a => OnEditAthlete(a, Return);
        profile.EditWorkoutRequested += (w, name) => OnEditWorkout(w, name, Return);
        profile.AthleteDeleted += ShowAthletesList;
        profile.OpenFormRequested += copyId => ShowFormFill(copyId, Return);
        profile.OpenFormsRequested += () => ShowForms(back: Return);
        profile.OpenFileRequested += file => ShowFile(file, Return);
        Show(profile, "Προφίλ αθλητή", back);
    }

    /// <summary>An Excel file from «Αρχεία», as a table.</summary>
    private void ShowFile(AthloTrack.Core.Models.AthleteFile file, Action back)
    {
        var vm = new AthloTrack.ViewModels.Files.XlsxViewerViewModel(Resolve<AthloTrack.Core.Data.IAthleteFileRepository>(),
            Resolve<AthloTrack.Core.Auth.SessionState>(), file);
        Show(vm, "Αρχείο", back);
    }

    // Editors: Αποθήκευση, Άκυρο and back all return to where the editor was opened from
    // (the athlete's profile, or Προπονήσεις).

    private void OnAddMeasurement(Guid athleteId, Action toProfile)
    {
        var vm = Resolve<AddMeasurementViewModelFactory>().Create(athleteId);
        vm.Saved += toProfile;
        vm.Cancelled += toProfile;
        Show(vm, vm.Title, toProfile);
    }

    private void OnEditMeasurement(Measurement measurement, Action toProfile)
    {
        var vm = Resolve<AddMeasurementViewModelFactory>().CreateForEdit(measurement);
        vm.Saved += toProfile;
        vm.Cancelled += toProfile;
        Show(vm, vm.Title, toProfile);
    }

    private void OnAddWorkout(Guid athleteId, string athleteName, Action toProfile)
    {
        var vm = Resolve<AddWorkoutViewModelFactory>().Create(athleteId, athleteName);
        vm.Saved += toProfile;
        vm.Cancelled += toProfile;
        Show(vm, vm.PageTitle, toProfile);
    }

    private void OnEditWorkout(WorkoutProgram workout, string athleteName, Action toProfile)
    {
        var vm = Resolve<AddWorkoutViewModelFactory>().CreateForEdit(workout, athleteName);
        vm.Saved += toProfile;
        vm.Cancelled += toProfile;
        Show(vm, vm.PageTitle, toProfile);
    }

    private void OnAddAthlete()
    {
        var vm = Resolve<AddAthleteViewModel>();
        vm.Saved += ShowAthletesList;
        vm.Cancelled += ShowAthletesList;
        Show(vm, vm.Title, ShowAthletesList);
    }

    // ---- «Έντυπα» ----

    /// <param name="showCompleted">Open on «Συμπληρωμένα» (from Πρόσφατα); null: the last category used.</param>
    private void ShowForms(Action back, bool? showCompleted = null)
    {
        var vm = new FormsViewModel(Resolve<AthloTrack.Core.Data.IFormRepository>(),
            Resolve<AthloTrack.Core.Data.IAthleteRepository>(), Resolve<AthloTrack.Core.Auth.IAppPreferences>(), showCompleted);
        void Return() => ShowForms(back);
        vm.NewFormRequested += () => ShowFormEditor(null, locked: false, back: Return, saved: f => ShowFormDetail(f, Return));
        vm.OpenFormRequested += f => ShowFormDetail(f, Return);
        vm.OpenCopyRequested += copyId => ShowFormFill(copyId, Return);
        Show(vm, "Έντυπα", back);
    }

    private void ShowFormEditor(FormDefinition? form, bool locked, Action back, Action<FormDefinition> saved)
    {
        var vm = new FormEditorViewModel(Resolve<AthloTrack.Core.Data.IFormRepository>(),
            Resolve<AthloTrack.Core.Auth.SessionState>(), form, locked);
        vm.Saved += saved;
        vm.Cancelled += back;
        Show(vm, vm.PageTitle, back);
    }

    /// <param name="back">Back to «Έντυπα».</param>
    private void ShowFormDetail(FormDefinition form, Action back, string? info = null)
    {
        var vm = new FormDetailViewModel(Resolve<AthloTrack.Core.Data.IFormRepository>(),
            Resolve<AthloTrack.Core.Data.IAthleteRepository>(), form, info);
        void Return() => ShowFormDetail(vm.Form, back);
        vm.EditRequested += (f, locked) => ShowFormEditor(f, locked, back: Return, saved: s => ShowFormDetail(s, back));
        vm.SendRequested += f =>
        {
            var send = new FormSendViewModel(Resolve<AthloTrack.Core.Data.IFormRepository>(),
                Resolve<AthloTrack.Core.Data.IAthleteRepository>(), f);
            send.Sent += count => ShowFormDetail(f, back,
                count == 0 ? "Όλοι οι επιλεγμένοι αθλητές το είχαν ήδη." : count == 1 ? "Στάλθηκε σε 1 αθλητή." : $"Στάλθηκε σε {count} αθλητές.");
            send.Cancelled += Return;
            Show(send, "Αποστολή σε…", Return);
        };
        vm.OpenAnswersRequested += (copy, _, _) => ShowFormFill(copy.Id, Return);
        vm.CopyCreated += copy => ShowFormDetail(copy, back, "Δημιουργήθηκε αντίγραφο. Δεν έχει σταλεί σε κανέναν.");
        vm.Deleted += back;
        Show(vm, "Έντυπο", back);
    }

    /// <summary>A copy of a form: the athlete fills it in, the coach (or a submitted one) reads it.</summary>
    private void ShowFormFill(Guid copyId, Action back)
    {
        var vm = new FormFillViewModel(Resolve<AthloTrack.Core.Data.IFormRepository>(),
            Resolve<AthloTrack.Core.Data.IAthleteRepository>(), Resolve<AthloTrack.Core.Auth.SessionState>(), copyId,
            Resolve<AthloTrack.Core.Auth.IAppPreferences>());
        Show(vm, "Έντυπο", back);
    }

    private void OnEditAthlete(Athlete athlete, Action toProfile)
    {
        var vm = Resolve<AddAthleteViewModel>();
        vm.BeginEdit(athlete);
        vm.Saved += toProfile;
        vm.Cancelled += toProfile;
        Show(vm, vm.Title, toProfile);
    }
}
