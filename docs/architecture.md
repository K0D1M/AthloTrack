# Architecture

```
            ┌──────────────── AthloTrack (shared Avalonia UI) ───────────────┐
            │ Views (.axaml)  ·  ViewModels (CommunityToolkit.Mvvm)  ·  Styles │
            └───────────────────────────────┬─────────────────────────────────┘
                                            │
                    AthloTrack.Core: models · repositories · auth · push
                                            │  supabase-csharp (anon key + user JWT)
                                            ▼
     Supabase: Postgres + RLS · Auth · Storage "avatars" · Edge Function "push"
                                            │  FCM HTTP v1
                                            ▼
                               Firebase Cloud Messaging → Android phones

  Platform heads: AthloTrack.Browser (WASM) · AthloTrack.Android · AthloTrack.Desktop · AthloTrack.WinUI (paused)
```

The app talks to Supabase directly: it has no backend server of its own. Access control lives in the database (Row Level Security). The client only holds the public anon key and the signed-in user's session.

## Projects

### AthloTrack.Core
This project has no UI dependencies.
- `Models/` holds the domain types (`Athlete`, `Coach`, `Measurement`, `WorkoutProgram`, `AppNotification`).
- `Supabase/Rows/` holds the Postgrest row models. These are mapped to the domain types in the repositories.
- `Data/` holds the repositories (`IAthleteRepository`, `IMeasurementRepository`, `IWorkoutRepository`, `INotificationRepository`, `ICoachRepository`) and `AvatarService` (the private `avatars` bucket, read through signed URLs).
- `Auth/` holds `AuthService` (sign in and sign up, and role detection from the `coaches` and `athletes` tables), `AuthErrors` (Supabase Auth errors in Greek), `SessionInitializer` (restores the saved session at start-up), `SessionState` (the current user and role), `ICredentialStore` and `IAppPreferences`. Each platform provides its own credential store and preferences store (`localStorage`, Android `SharedPreferences`, a file under `%LOCALAPPDATA%\AthloTrack\prefs`); without one, an in-memory store is used.
- `Push/PushRegistrationService.cs` registers this device's push token for the signed-in user through the RPC `claim_device_token`, and removes it on logout. `IPushTokenProvider` is supplied by the Android head. On other heads no token provider is registered, so push registration does nothing.
- `Workouts/WorkoutMarkup.cs` holds the workout-text markup (`## ` heading, `- ` bullet, `1. ` numbered, `**bold**`; any other line stays as typed) and the editor's helpers: bold and line-prefix toggles, list continuation on a new line, and the exercise builder's line format. It is pure and unit-tested. The content stays plain text in the database, so notifications, older app versions and old workouts are unaffected.
- `DependencyInjection/CoreServiceRegistration.cs` registers all of the above.

Three Postgrest-csharp pitfalls:
- Don't update a `date` column with `.Set(x => x.TargetDate, someDateTime)`: it is sent as UTC, so a local midnight in Greece lands on the previous day. Update the whole row model instead (see `WorkoutRepository.UpdateAsync`).
- A predicate can't contain method calls. Compute values such as `Guid.Parse(...)` into a local variable first, then use the variable in `.Where(x => x.Id == id)`.
- Don't combine **three or more** conditions with `&&` in one `Where`: the library builds a nested filter that PostgREST rejects (`PGRST100`). Chain one `.Where(...)` per condition instead (see `NotificationRepository.GetUnreadForAthleteAsync`).

### AthloTrack (shared UI)
- `App.axaml.cs` builds the DI container, restores the session and chooses the root view: `LoginView`, `SetPasswordView` or `MainView`. The root is a single `ContentControl` whose content is swapped, because Android reads the main view only once, when the activity is created.
- `ViewModels/` holds one view model per screen, plus factories for the ones that need parameters (for example `AthleteProfileViewModelFactory`). They don't reference Avalonia types; photos are passed around as `byte[]`. That is also why the WinUI head can reuse them unchanged.
- `Views/` holds the views, resolved by `ViewLocator` by name. `Views/Controls/` has:
  - `Avatar`, and `GreekDatePicker` (a date picker with Greek ημέρα/μήνας/έτος placeholders)
  - `SeenTracker`, an attached property that runs a command once its control has been on screen for a second (workout read receipts)
  - `ProgressChartView`, which turns the profile's progress data into a LiveCharts chart
  - `Reveal`, which opens and closes a month or week by growing its height, and `DrawnCheck`, the ✓ after «Ολοκληρώθηκε»
  - `WorkoutText`, which shows a workout's text formatted, and `CoachPresence`, the coach's Παρών/Απών dot
- `Services/NotificationNavigation.cs` carries a tapped push's request (open Προπονήσεις, mark the notification read) to `MainView`, and `Services/ChartFonts.cs` gives the chart the bundled Inter font.
- `Services/PhotoPicker.cs` and `Services/PhotoProcessor.cs` handle photo selection and resize the photo before upload.
- `Styles/Theme.axaml` holds the brand colours and gradients, and `Styles/Icons.axaml` the path icons.
- `Assets/supabase.config.json` holds the Supabase URL and anon key. It is embedded and read by `AppBootstrap.LoadSupabaseConfig`.
- `AppBootstrap.RegisterPlatformServices` is how each head registers its own services (credential store, push token provider).

The workout editor (`AddWorkoutView`) handles the toolbar in its code-behind, because it needs the TextBox selection; the logic itself is in `WorkoutMarkup`. List continuation reacts to the text change rather than the Enter key, so phone keyboards behave the same. `AddWorkoutViewModel` keeps an unsaved draft in `IAppPreferences` (key `workout.draft.new.{athleteId}` or `workout.draft.edit.{workoutId}`), written on every change and cleared by Αποθήκευση, Άκυρο or Απόρριψη. An edit draft records a fingerprint of the workout it started from, and is dropped if the workout has changed since.

The progress chart works in two steps. `AthleteProfileViewModel` produces plain data (`ProgressChart`: date labels plus one `ChartLine` per metric), and `AthleteProfileView.BuildChart` draws it with **LiveCharts 2** (`ProgressChartView`). Zoom and pan are off, so dragging over the chart scrolls the page; a tap shows a point's values.

**Motion.** Entrances (list rows one after another, the tab icon's bounce) are styles in `Styles/Entrances.axaml`; page changes, windows, menus and counters are started from `Views/Motion.cs`. `Services/MotionSettings.cs` holds «Λιγότερη κίνηση»: it removes `Entrances.axaml` from the app's styles and reduces the rest to a fade. Until the user chooses, it follows the device (`prefers-reduced-motion`, or Android's animator scale 0). Animate opacity and transforms where possible: the website has one UI thread.

**Password managers.** Avalonia draws its own text boxes, so browsers and Android don't see a login. `LoginView` and `SetPasswordView` describe their boxes through `Services/LoginAutofill.cs`, and a head can implement `ILoginAutofill`:
- Browser: `LoginFormAutofill.cs` and `wwwroot/login.js` put a real HTML `<form>` exactly over the app's boxes, and the user types in it. Bitwarden ignores invisible or covered fields, so the form can't hide behind the canvas. If the script doesn't load, the app's own boxes work. JavaScript callbacks arrive outside Avalonia's dispatcher, so they are posted to it.
- Android: `AutofillHost.cs` wraps the app's view and reports the boxes to the autofill framework as virtual views.
- Desktop: Windows has no autofill for apps.

Passwords are never stored or logged there.

### Platform heads
| Head | Credential store | Notes |
|---|---|---|
| `AthloTrack.Browser` | `localStorage` | WASM build: needs `WasmBuildNative` for SkiaSharp, `TrimmerRootAssembly` for the Supabase and Newtonsoft assemblies (reflection), and the el-GR culture pinned in `wwwroot/main.js` |
| `AthloTrack.Android` | `session.bin` in the app's private files folder, AES-256-GCM encrypted with a key kept in the Android Keystore (older plain `session.json` files are migrated) | Firebase messaging service, notification channel `athlotrack`, and the `POST_NOTIFICATIONS` permission on Android 13+ |
| `AthloTrack.Desktop` | DPAPI-encrypted file in `%LOCALAPPDATA%\AthloTrack` | The quickest way to run the app during development |
| `AthloTrack.WinUI` | Windows | Paused, and no longer builds: it links the shared view models through `Compile Include`, and they now use features it doesn't have (plain chart data, edit/seen commands) |

## Tests
`AthloTrack.Tests` (xUnit v3) has two kinds of tests:
- **Unit tests** for the view models and helpers, using in-memory fakes of the repositories (`Fakes.cs`).
- **Integration tests** that run the real queries against Supabase as the test accounts. They catch filters PostgREST rejects. They are skipped unless `ATHLOTRACK_TEST_ATHLETE_EMAIL`/`_PASSWORD` and `ATHLOTRACK_TEST_COACH_EMAIL`/`_PASSWORD` are set. Use throwaway test accounts only: the live project keeps none, so create them for the run and delete them afterwards (see [administration.md](administration.md#testing)).

```powershell
dotnet test --project AthloTrack.Tests
```

## Android keyboards
Since 1.29 the app uses Avalonia's text boxes as they are, with no keyboard workarounds (the user's choice, on Avalonia 12.1.6):
- word suggestions and autocorrect are on again in every field;
- the email boxes declare `TextInputOptions.ContentType="Email"` (the keyboard shows @), the password boxes `Password`, and the code boxes `Digits`;
- on the website there is no `ime-fix.js` any more.

Earlier versions turned suggestions off (`ShowSuggestions=False`), declared multi-line boxes to Android, and replayed Samsung Keyboard's text on the web, because Avalonia then lost keystrokes while the keyboard composed words. If lost or doubled letters come back (e.g. only «te» of «test», an email without @, the email landing in the password box), test on the emulator with Gboard and Samsung Keyboard, and see git history before 1.29 for those fixes.

The app is drawn edge-to-edge, so Android doesn't shrink it for the keyboard. `App.OnInputPaneChanged` does: the root's bottom padding becomes the keyboard's height (`TopLevel.ClientSize.Height - EndRect.Top`, already in device-independent units), and the focused control is brought into view. `MainView` hides the tab bar while the keyboard is open. `KeyboardInset` only tells views whether it is open (the login motto, the workout editor's caret); it adds no margins of its own.

The phone's keyboard doesn't resize the app's view. `AddWorkoutView` therefore listens to `TopLevel.InputPane` and, while the keyboard is open, ends the form above it and scrolls the line being typed into view.

## Light/Dark theme
`Styles/Theme.axaml` keeps the brand colours (blue gradients, gold) the same in both themes. The surface colours are theme tokens in `ResourceDictionary.ThemeDictionaries` (`Light` and `Dark`):
- `SurfaceBrush` and `CardBrush`
- `TintBrush` and `TintStrongBrush`
- `DividerBrush`
- `BrandSupportBrush`, the body text
- `HeadingBrush` and `MutedTextBrush`
- `NoticeBrush` and `NoticeBorderBrush`
- `SkeletonBrush`
- `SuccessBrush` and `DangerBrush`
- `CardTintGradient` and `PageBackdropGradient`

**Rules:**
- On a page or card surface, use these with `DynamicResource`, never a literal colour; a `StaticResource` wouldn't follow a theme switch.
- Colours on the blue gradients (white text, `#CFE3FF`) stay literal.
- Text on gold uses `OnAccentBrush`.
- Controls that set colours in code (`WorkoutText`, `CoachPresence`) bind to the tokens with `GetResourceObservable`.
- The chart is redrawn on `ActualThemeVariantChanged`.

`Services/ThemeService.cs` applies the choice from Ρυθμίσεις (`ViewModels/ThemeChoice.cs`, stored in `IAppPreferences` as `app.theme`) as `Application.RequestedThemeVariant`, at start-up and whenever it changes. `System` means `ThemeVariant.Default`, which follows the device.

## Month groups
The athlete profile shows its measurements and workouts by month. `ViewModels/MonthGroupViewModel.cs` builds the groups:
- `MonthGroups.Build` returns `MeasurementMonth` / `WorkoutMonth`. These are concrete types because compiled XAML bindings can't name a generic.
- Newest month first, and the newest month starts open.
- The first group of an older year carries the year separator.
- A reload keeps each month's open or closed state.

The flat `Measurements` and `Workouts` lists remain for the chart and the empty states. Inside a group the nearest `ItemsControl` is the group's, so the item templates reach the profile's commands through `$parent[UserControl]`.

## Motion and loading
Animations are subtle (about 200 ms), because the web build has one UI thread and phones can be slow.
- `Styles/Motion.axaml`:
  - `.appear` fades and lifts a control in when it's created; with `.appear-shown` it does so when a bound `shown` class switches on.
  - `ItemsControl.fadeitems` fades each list row in.
  - `Border.skeleton` is a pulsing placeholder, and `ProgressBar.topline` is the thin loading line along a screen's top.
  - Brand buttons scale slightly when pressed, and the `Spinner` control turns.
- `Views/Motion.cs` fades a page in when a section opens (`MainView.Show`) and fades the root in on login and logout (`App.SetRoot`). It animates the new content instead of using a `TransitioningContentControl`, because the sections are nested `ContentPage`s.
- Screens with `IsLoading` also have `ShowSkeleton`, which is true only on their **first** load: placeholders shaped like the content show then. Later reloads keep the content and show only the top line.
- Save buttons show a `Spinner` while `IsBusy`, and keep their brand colours, dimmed, while disabled.
- The login form focuses Email when it opens. At start-up it waits until `LoginViewModel.IsReady`, after the silent sign-in attempt, so a signed-in user never sees the keyboard flash.
- `Views/KeyboardInset.cs` reports how much of a view the phone keyboard covers, because the app's view isn't resized for it. The login screen and the workout editor use it to keep their content above the keyboard.

## Shell and back navigation
`Views/MainView` is a `ContentPage` hosted by `PageNavigationHost` (`App.CreateMainShell`). It has three rows: a top bar (Up arrow, title, own photo), the current page, and a bottom bar.
- **Bottom bar:** `ListBox TabBar` with five items in `NotificationNavigation`'s section order (`WorkoutsSection = 2`).
  - The items use their own `ItemContainerTheme` (`TabItemTheme`), not based on Fluent's, so Fluent's selection block doesn't show.
  - Each item holds an `.outline` and a `.filled` icon (`Tab*Outline` / `Tab*Filled` in `Styles/Icons.axaml`). Styles show the filled one on `:selected`. The dumbbell has no MDI outline, so its outline state is the same geometry drawn as a stroked `Path`.
  - Σχετικά is a sub-page of Ρυθμίσεις.
- **Safe area:** `AutomaticallyApplySafeAreaPadding` is off on `MainView`: `App` pads the whole root clear of the Android status and navigation bars (see PIN lock › Safe area), and padding on `MainView` as well would double both gaps.
- **Back:** `Show(page, title, back)` stores where back goes from the page shown. It's null on a section's root.
  - The profile goes back to the page that opened it (Αθλητές or Ημερολόγιο).
  - Editors go back to the profile without calling Cancel, so a workout draft stays saved.
  - The Up arrow and Android's back button and gesture (`TopLevel.BackRequested`, which Avalonia raises from the activity's `OnBackPressedDispatcher`) both use it.
  - The page on screen is asked first through `Views/IHandlesBack` (the profile closes its **+** menu).
  - Then the sub-page goes back. On a non-home tab, back selects Πρόσφατα. On Πρόσφατα the event is left unhandled, so Android moves the app to the background.
  - The manifest sets `enableOnBackInvokedCallback="true"` (predictive back).

## Workout answers, reminders and notification links
- **Answers:** `WorkoutProgram.IsAnswered` is `CompletedAt` or `NotCompletedAt` (final, enforced by `guard_workout_athlete_edit`). Both answer buttons go through `AnswerAsync` in `AthleteProfileViewModel` and `WorkoutsViewModel`, which asks `WorkoutAnswerSettings.ConfirmText` first unless `workout.confirm_answer` is off (Ρυθμίσεις).
- **Choice and cancel (013):** a new workout is `WorkoutProgram.IsPending` until the athlete's `AcceptAsync` («Θα το κάνω») or `DeclineAsync(reason)` («Δεν θα το κάνω»); only `CanAnswerOutcome` (accepted, open) shows the final answer buttons. `IsClosed` (cancelled, declined or answered) hides the bell. Accept goes through `AnswerAsync` like the answers; decline always asks, with the optional reason (`ConfirmPrompt.AskWithReason` in Προπονήσεις, `ConfirmWantsReason` / `ConfirmReason` in the profile). The coach's `CancelAsync` / `RestoreAsync` call `cancel_workout` / `restore_workout`; refusals arrive as `WorkoutCancelException(CancelRefusal)`. A cancelled card is dimmed (`Border.workoutitem.cancelled`, `WorkoutListItemViewModel.CardOpacity`). The new columns are `ignoreOnInsert/ignoreOnUpdate` too, but unlike 012 the client needs 013 first: without `accepted_at` every workout reads as pending.
- **Start time (014):** `WorkoutProgram.StartTime` (`TimeOnly?`) is stored as Postgres `time`, carried as text in `WorkoutProgramRow.StartTime`; `WhenText` shows «dd/MM/yyyy · HH:mm». The form uses `Views/Controls/GreekTimePicker` (24-hour, 5-minute steps, Greek placeholders) and «Χωρίς ώρα»; drafts are version "2" (with the time), and version "1" drafts still restore. Unlike the 012/013 columns, `start_time` is sent on insert and update, so 014 must run before this client is deployed.
- **Reminders:** `IWorkoutRepository.RemindAsync` calls `remind_workout`; its refusals arrive as `WorkoutReminderException(ReminderRefusal)` and are shown in Greek. The bell's cooldown is `WorkoutProgram.ReminderRecentlySent`.
- **Row model:** `not_completed_at` / `last_reminded_at` are `ignoreOnInsert/ignoreOnUpdate` in `WorkoutProgramRow`, so saving a whole row never sends them (and works on a database without 012).
- **Notification → workout:** a tapped card (`RecentViewModel.OpenNotificationRequested`) or a push with one notification id (`MainView.OpenNotificationTargetAsync`, which reads the notification for `related_workout_id`) opens the athlete profile with `focusWorkoutId`. The profile opens that month, sets `FocusedWorkout`, and the view scrolls to it and tints it (`Border.workoutitem.focused`). A group summary still opens Προπονήσεις.
- **Weeks:** `WorkoutMonth.Weeks` (`MonthGroups.Weeks`): fixed 7-day blocks of the month, newest first. Each `WorkoutWeek` opens and closes like a month (`IsExpanded`, `Toggle`); the newest week of the newest month starts open, and a rebuild keeps each week's state by `Key` ("yyyy-MM-wN").
- **Photo preview:** `Avatar.CanPreview` raises `Services/PhotoPreview`; `MainView` shows the overlay (`PhotoOverlay`), closed by a tap or back.

## PIN lock
A per-device unlock PIN (`Services/PinLock`), not a server credential.
- **Storage:** `IAppPreferences` keys `pin.user` (the login it belongs to; another login clears it), `pin.salt`, `pin.hash` (PBKDF2-SHA256, `pin.iter` iterations), `pin.failures`. The 5th wrong PIN in a row clears it (`LockedOut`). Logout clears it too.
- **When:** `App.OnLoginSucceeded` locks after a *restored* session (`LoginViewModel.LastLoginWasRestored`), never after a typed password. On return from the background after more than `PinLock.LockAfter` (1 minute): Android and the browser through `IActivatableLifetime` (`ActivationKind.Background`), desktop through the window's `Deactivated`/`Activated`.
- **Layering:** every head shows `App._shell`, a `Grid` of `_root` (login / main shell) and `_lockLayer` above it, so locking keeps the app as it was. `PinPadView`/`PinPadViewModel` (modes Unlock, Create, ConfirmCurrent) is the keypad. Ρυθμίσεις asks for it through `Services/PinPrompt`. While it shows, `MainView` gives Android's back to `App.TryCancelPinPad` (a prompt is cancelled; the lock itself is never skipped).
- **Safe area (Android status / navigation bars):** because the root is `_shell`, not the PageNavigationHost, the host no longer applies the insets; `App.WatchSafeArea` puts `InsetsManager.SafeAreaPadding` on `_root` and `_lockLayer` as padding (the root's dark brand colour fills the strips). The property is re-read on `ScalingChanged` and resize: the first `SafeAreaChanged` on Android arrives before the scaling is known, in physical pixels, with no later event.
- **Opening screen (splash):** `Views/SplashView` sits over `_root` and `_lockLayer` in `_shell` at start. `App.RunSplashAsync` shows it for at least 1.8 s (1 s in the browser, whose `index.html` loading screen looks the same) and until `LoginViewModel.IsReady` (the saved session was tried); then the logo moves onto `LoginView.LogoElement`, or the splash fades over the main screen / PIN lock. Android's own launch screen (`splash_logo`, `#003366`, same size and place) stays up until the splash has rendered (`App.SplashReady`, `MainActivity.HoldLaunchScreen`, Android 12+).
- **Security note:** it keeps someone who picks up an unlocked device out. It isn't encryption: the session tokens stay in the platform credential store (plain localStorage in the browser), and a 6-digit PIN's hash can be brute-forced by someone who can read the device storage.

## Roles in the UI
The login screen has two steps. First the user picks **Προπονητής** or **Αθλητής** (or creates an athlete account). That choice decides which profile table `SessionInitializer` checks the login against. `LoginViewModel` remembers the role of the last successful login (`IAppPreferences`, key `login.last_role`) and opens that form directly next time.

**Administrators** (`UserRole.Admin`, a row in `admins`) have no card on the login screen:
- If a login has no profile for the chosen role, `LoginViewModel` tries `Admin` before showing «Δεν βρέθηκε προφίλ…», so an admin uses either form.
- Session restore tries `Admin` first, then `Coach`, then `Athlete`.
- A failing admin lookup (e.g. before `011_admin.sql` exists) is treated as "not an admin" and never blocks the others.
- `MainView` builds the bottom bar per role: admins get Επισκόπηση, Προπονητές, Αθλητές, Ειδοποιήσεις and Ρυθμίσεις (`ViewModels/Admin/*`, `Views/Admin/*`, data through `IAdminRepository`). Coaches and athletes keep their tabs and order (`NotificationNavigation.WorkoutsSection = 2`).

`SessionState.Role` is `Coach` or `Athlete` for everyone else, and the shared screens adapt to it:
- A coach sees all of their athletes, the **+** menus (new athlete, measurement, workout) and the completion notifications.
- An athlete sees only their own profile. `IsOwnProfile` shows the **Ολοκληρώθηκε** button and the photo editing. They also see their coach and their new-workout notifications.

The database enforces these rules no matter what the UI shows. See [database.md](database.md).

## Package versions
Versions are set centrally in `Directory.Packages.props`.
- Keep all Avalonia packages on the same version.
- `SkiaSharp.HarfBuzz` is pinned to Avalonia's SkiaSharp version: an older one lacks a text-shaping method, and the chart fails with "Method not found".
- `Xamarin.AndroidX.Lifecycle.Process` is pinned to match the Lifecycle version Avalonia brings.
- `LiveChartsCore.SkiaSharpView.Avalonia` supports Avalonia 12 from 2.2.0.
