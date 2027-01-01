using System;
using System.Collections.Generic;
using System.Linq;
using AthloTrack.Services;
using AthloTrack.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AthloTrack.Views;

public partial class AthleteProfileView : UserControl, IHandlesBack
{
    /// <summary>Back closes an open confirmation or the "+" menu first, like native dialogs and menus.</summary>
    public bool TryHandleBack()
    {
        if (DataContext is AthleteProfileViewModel { IsConfirming: true } vm)
        {
            vm.CancelConfirmCommand.Execute(null);
            return true;
        }
        if (DataContext is AthleteProfileViewModel { IsFileSheetOpen: true } sheet)
        {
            sheet.CloseFileSheetCommand.Execute(null);
            return true;
        }
        if (!_addMenuOpen) return false;
        ShowAddMenu(false);
        return true;
    }

    public AthleteProfileView()
    {
        InitializeComponent();

        // The chart is (re)built from the view model's plain data whenever it changes.
        DataContextChanged += (_, _) =>
        {
            if (DataContext is AthleteProfileViewModel vm)
            {
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName is nameof(AthleteProfileViewModel.Chart))
                    {
                        BuildChart(vm.Chart);
                    }
                    else if (e.PropertyName is nameof(AthleteProfileViewModel.FocusedWorkout) && vm.FocusedWorkout is { } focus)
                    {
                        ShowFocused(focus);
                    }
                    else if (e.PropertyName is nameof(AthleteProfileViewModel.FocusedMeasurement) && vm.FocusedMeasurement is { } measure)
                    {
                        ShowFocused(measure, "measureitem");
                    }
                };
                BuildChart(vm.Chart);
                if (vm.FocusedWorkout is { } focused) ShowFocused(focused); // loaded before the view existed
                if (vm.FocusedMeasurement is { } measured) ShowFocused(measured, "measureitem");
            }
        };
        // Light/Dark switched in Ρυθμίσεις: redraw the chart in the new colours.
        ActualThemeVariantChanged += (_, _) => BuildChart((DataContext as AthleteProfileViewModel)?.Chart);
    }

    /// <summary>Opened from a notification: scroll to that workout and tint it for a moment.</summary>
    private void ShowFocused(object item, string itemClass = "workoutitem")
    {
        // After the month has opened and been laid out.
        Avalonia.Threading.DispatcherTimer.RunOnce(() =>
        {
            var border = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(this)
                .OfType<Border>()
                .FirstOrDefault(b => b.Classes.Contains(itemClass) && ReferenceEquals(b.DataContext, item));
            if (border is null) return;
            border.BringIntoView();
            border.Classes.Add("focused");
            Avalonia.Threading.DispatcherTimer.RunOnce(() => border.Classes.Remove("focused"), TimeSpan.FromSeconds(2));
        }, TimeSpan.FromMilliseconds(350));
    }

    private void BuildChart(ProgressChart? chart) =>
        ChartHost.Child = chart is null
            ? null
            : Controls.ProgressChartView.Create(chart, ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark,
                animate: !MotionSettings.IsReduced);

    // ---- "+" in-page menu ----
    private bool _addMenuOpen;

    private void ShowAddMenu(bool show)
    {
        _addMenuOpen = show;
        AddMenuDismiss.IsVisible = show;
        if (show)
        {
            AddMenu.IsVisible = true;
            Motion.PopIn(AddMenu, new Avalonia.RelativePoint(1, 1, Avalonia.RelativeUnit.Relative)); // from the «+»
        }
        else if (AddMenu.IsVisible)
        {
            Motion.FadeOut(AddMenu, () => AddMenu.IsVisible = false);
        }
    }

    private void OnToggleAddMenu(object? sender, RoutedEventArgs e) => ShowAddMenu(!_addMenuOpen);

    private void OnAddMenuDismiss(object? sender, Avalonia.Input.PointerPressedEventArgs e) => ShowAddMenu(false);

    private void OnAddMeasurement(object? sender, RoutedEventArgs e)
    {
        ShowAddMenu(false);
        (DataContext as AthleteProfileViewModel)?.AddMeasurementCommand.Execute(null);
    }

    /// <summary>«Προσθήκη αρχείου»: pick an .xlsx (phone, browser or PC) and hand it to the view model.</summary>
    private async void OnAddFile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AthleteProfileViewModel vm || TopLevel.GetTopLevel(this) is not { } top) return;
        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Αρχείο Excel",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new Avalonia.Platform.Storage.FilePickerFileType("Excel (.xlsx)")
                    {
                        Patterns = ["*.xlsx"],
                        MimeTypes = [AthloTrack.Core.Data.AthleteFileRepository.ContentType],
                    },
                ],
            });
            if (files.Count == 0) return;
            await using var stream = await files[0].OpenReadAsync();
            // Phone and browser streams can't seek: copy first.
            using var copy = new System.IO.MemoryStream();
            await stream.CopyToAsync(copy);
            vm.FilePicked(files[0].Name, copy.ToArray());
        }
        catch (Exception ex)
        {
            // async void: never let a picker error take the app down.
            vm.FilesError = $"Το αρχείο δεν άνοιξε: {ex.Message}";
        }
    }

    private void OnAddWorkout(object? sender, RoutedEventArgs e)
    {
        ShowAddMenu(false);
        (DataContext as AthleteProfileViewModel)?.AddWorkoutCommand.Execute(null);
    }

    // File picking and image decoding are UI concerns, so they live here; the view model only
    // receives the finished bytes.
    private async void OnChangePhoto(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AthleteProfileViewModel vm) return;
        try
        {
            var picked = await PhotoPicker.PickAvatarAsync(this);
            if (picked is null) return;
            if (picked.Jpeg is null)
            {
                vm.ErrorMessage = picked.Error;
                return;
            }
            await vm.UploadPhotoAsync(picked.Jpeg, PhotoProcessor.ContentType);
        }
        catch (Exception ex)
        {
            // async void: an escaped exception would take the app down.
            vm.ErrorMessage = $"Η φωτογραφία δεν αποθηκεύτηκε: {ex.Message}";
        }
    }
}
