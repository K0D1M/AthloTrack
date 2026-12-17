using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using AthloTrack.Core.Forms;
using AthloTrack.ViewModels;

namespace AthloTrack.Views;

public partial class FormEditorView : UserControl, IHandlesBack
{
    private MenuFlyout? _menu;

    /// <summary>Back closes an open field menu or question first, not the form with its unsaved changes.</summary>
    public bool TryHandleBack()
    {
        if (_menu is { IsOpen: true } menu)
        {
            menu.Hide();
            return true;
        }
        if (DataContext is not FormEditorViewModel { Confirm: { IsOpen: true } confirm }) return false;
        confirm.CancelCommand.Execute(null);
        return true;
    }

    public FormEditorView()
    {
        InitializeComponent();
        DocumentView.FieldTapped += OnFieldTapped;
        // A long document is cut, with «Εμφάνιση ολόκληρου» under it.
        DocumentView.SizeChanged += (_, _) => UpdateExpand();
    }

    private const double FoldedHeight = 320;

    private void OnToggleDocument(object? sender, RoutedEventArgs e)
    {
        DocumentFrame.MaxHeight = double.IsInfinity(DocumentFrame.MaxHeight) ? FoldedHeight : double.PositiveInfinity;
        UpdateExpand();
    }

    private void UpdateExpand()
    {
        var open = double.IsInfinity(DocumentFrame.MaxHeight);
        DocumentView.Measure(new Avalonia.Size(Math.Max(1, DocumentView.Bounds.Width), double.PositiveInfinity));
        ExpandButton.IsVisible = open || DocumentView.DesiredSize.Height > FoldedHeight - 20;
        ExpandButton.Content = open ? "Σύμπτυξη" : "Εμφάνιση ολόκληρου";
    }

    /// <summary>A field's chip: its kind, required or not, or remove it.</summary>
    private void OnFieldTapped(FormField field, Control chip)
    {
        if (DataContext is not FormEditorViewModel vm) return;
        var menu = new MenuFlyout();
        foreach (var kind in Enum.GetValues<FormFieldKind>())
        {
            var item = new MenuItem
            {
                Header = FormFields.Name(kind),
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = kind == field.Kind,
            };
            item.Click += (_, _) => vm.ChangeField(field, kind: kind);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var required = new MenuItem { Header = "Υποχρεωτικό", ToggleType = MenuItemToggleType.CheckBox, IsChecked = field.Required };
        required.Click += (_, _) => vm.ChangeField(field, required: !field.Required);
        menu.Items.Add(required);
        var remove = new MenuItem { Header = "Διαγραφή πεδίου" };
        remove.Click += (_, _) => vm.ChangeField(field, remove: true);
        menu.Items.Add(remove);
        _menu = menu;
        menu.ShowAt(chip);
    }

    /// <summary>«Εισαγωγή από Word»: pick a .docx (phone, browser or PC) and hand its text to the form.</summary>
    private async void OnImportWord(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not FormEditorViewModel vm || TopLevel.GetTopLevel(this) is not { } top) return;
        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Αρχείο Word",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("Word (.docx)")
                    {
                        Patterns = ["*.docx"],
                        MimeTypes = ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"],
                    },
                ],
            });
            if (files.Count == 0) return;
            await using var stream = await files[0].OpenReadAsync();
            // ZipArchive needs to seek: copy phone and browser streams first.
            using var copy = new System.IO.MemoryStream();
            await stream.CopyToAsync(copy);
            copy.Position = 0;
            vm.ImportDocx(copy);
        }
        catch (Exception ex)
        {
            // async void: never let a picker error take the app down.
            vm.DocumentError = $"Το αρχείο Word δεν άνοιξε: {ex.Message}";
        }
    }
}
