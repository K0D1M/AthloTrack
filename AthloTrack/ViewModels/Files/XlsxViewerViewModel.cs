using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AthloTrack.Core.Auth;
using AthloTrack.Core.Data;
using AthloTrack.Core.Files;
using AthloTrack.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AthloTrack.ViewModels.Files;

/// <summary>An Excel file from «Αρχεία», shown as a table: a tab per sheet, zoom.</summary>
public sealed partial class XlsxViewerViewModel : ViewModelBase
{
    public const double MinZoom = 0.4;
    public const double MaxZoom = 3;

    private readonly IAthleteFileRepository _files;
    private readonly SessionState _session;

    public XlsxViewerViewModel(IAthleteFileRepository files, SessionState session, AthleteFile file)
    {
        _files = files;
        _session = session;
        File = file;
        _ = LoadAsync();
    }

    public AthleteFile File { get; }
    public string Title => File.Title;

    /// <summary>The athlete opened it: the profile's «Νέο» goes.</summary>
    public event Action<AthleteFile>? MarkedRead;

    /// <summary>A tab per sheet (shown when there are several).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSeveralSheets))]
    public partial IReadOnlyList<SheetTab> Tabs { get; set; } = [];

    public bool HasSeveralSheets => Tabs.Count > 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSheetEmpty), nameof(IsTruncated))]
    public partial XlsxSheet? SelectedSheet { get; set; }

    partial void OnSelectedSheetChanged(XlsxSheet? value)
    {
        foreach (var tab in Tabs) tab.IsSelected = ReferenceEquals(tab.Sheet, value);
    }

    [RelayCommand]
    private void SelectSheet(SheetTab? tab)
    {
        if (tab is not null) SelectedSheet = tab.Sheet;
    }

    public bool IsSheetEmpty => SelectedSheet is { IsEmpty: true };
    public bool IsTruncated => SelectedSheet is { Truncated: true };

    public string TruncatedText => $"Δείχνονται οι πρώτες {XlsxReader.MaxRows:N0} γραμμές και {XlsxReader.MaxColumns} στήλες.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZoomText))]
    [NotifyCanExecuteChangedFor(nameof(ZoomInCommand), nameof(ZoomOutCommand))]
    public partial double Zoom { get; set; } = 1;

    public string ZoomText => $"{Math.Round(Zoom * 100)}%";

    [ObservableProperty]
    public partial bool IsLoading { get; set; } = true;

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [RelayCommand(CanExecute = nameof(CanZoomIn))]
    private void ZoomIn() => SetZoom(Zoom * 1.25);

    [RelayCommand(CanExecute = nameof(CanZoomOut))]
    private void ZoomOut() => SetZoom(Zoom / 1.25);

    private bool CanZoomIn() => Zoom < MaxZoom - 0.001;
    private bool CanZoomOut() => Zoom > MinZoom + 0.001;

    /// <summary>The user's zoom (−/+, two fingers, Ctrl + wheel): kept from then on.</summary>
    public void SetZoom(double zoom)
    {
        _userZoomed = true;
        Zoom = Math.Clamp(Math.Round(zoom, 2), MinZoom, MaxZoom);
    }

    /// <summary>
    /// The view knows the screen: a sheet wider than it is shown zoomed out to fit more of it, but
    /// never below 75% (text stays readable); one that fits, at 100%. Until the user zooms.
    /// </summary>
    public void FitWidth(double sheetWidth, double screenWidth)
    {
        if (_userZoomed || sheetWidth <= 0 || screenWidth <= 0) return;
        Zoom = sheetWidth > screenWidth ? Math.Round(Math.Max(0.75, screenWidth / sheetWidth), 2) : 1;
    }

    private bool _userZoomed;

    [RelayCommand]
    private Task RetryAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var bytes = await _files.DownloadAsync(File);
            // Big sheets take a moment: off the UI thread.
            var book = await Task.Run(() => XlsxReader.Read(bytes));
            Tabs = book.Sheets.Select(s => new SheetTab(s)).ToList();
            SelectedSheet = book.Sheets[0];
            await MarkReadAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task MarkReadAsync()
    {
        if (_session.IsCoach || File.ReadAt is not null) return;
        try
        {
            await _files.MarkReadAsync(File.Id);
            File.ReadAt = DateTimeOffset.UtcNow;
            MarkedRead?.Invoke(File);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AthloTrack] File read mark: {ex.Message}");
        }
    }
}

/// <summary>A sheet's tab in the viewer.</summary>
public sealed partial class SheetTab(XlsxSheet sheet) : ObservableObject
{
    public XlsxSheet Sheet { get; } = sheet;
    public string Name => Sheet.Name;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
