using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AthloTrack.Core.Auth;
using AthloTrack.Core.Data;
using AthloTrack.Core.Forms;
using AthloTrack.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AthloTrack.ViewModels;

/// <summary>
/// «Νέο έντυπο» / «Επεξεργασία εντύπου»: the title, the document (imported from a .docx; it is
/// edited in Word, not here) and the questions. Once an athlete has submitted it, the questions and
/// the document's fields are locked (the database refuses new questions too).
/// </summary>
public partial class FormEditorViewModel : ViewModelBase
{
    private readonly IFormRepository _forms;
    private readonly SessionState _session;
    private readonly FormDefinition? _existing;

    public FormEditorViewModel(IFormRepository forms, SessionState session, FormDefinition? existing = null, bool locked = false)
    {
        _forms = forms;
        _session = session;
        _existing = existing;
        IsLocked = locked;
        if (existing is not null)
        {
            Title = existing.Title;
            Intro = existing.Intro;
            IntroEditable = existing.IntroEditable;
            foreach (var q in existing.Questions) Questions.Add(FormQuestionEditor.From(q));
        }
    }

    public event Action<FormDefinition>? Saved;
    public event Action? Cancelled;

    public ConfirmPrompt Confirm { get; } = new();

    public bool IsNew => _existing is null;
    public string PageTitle => IsNew ? "Νέο έντυπο" : "Επεξεργασία εντύπου";

    /// <summary>Someone has submitted it: the questions can't change.</summary>
    public bool IsLocked { get; }
    public bool CanEditQuestions => !IsLocked;

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDocument), nameof(HasFields), nameof(DocumentSummary), nameof(ImportText), nameof(CanChooseIntroEditable))]
    public partial string Intro { get; set; } = string.Empty;

    public bool HasDocument => !string.IsNullOrWhiteSpace(Intro);

    public string ImportText => HasDocument ? "Αντικατάσταση από Word" : "Εισαγωγή από Word";

    /// <summary>The text has fields (from Word's blanks, or added): the athlete fills only those.</summary>
    public bool HasFields => FormFields.HasFields(Intro);

    /// <summary>Under «Έγγραφο»: what it's for, or how many fields it has.</summary>
    public string DocumentSummary
    {
        get
        {
            if (!HasDocument) return "Προαιρετικό. Γράψε το στο Word: τα κενά του (____, __/__/____, ☐) γίνονται πεδία για τον αθλητή.";
            var n = FormFields.Parse(Intro).Count;
            return n == 0 ? "Χωρίς πεδία · για αλλαγές, άλλαξέ το στο Word"
                : (n == 1 ? "1 πεδίο" : $"{n} πεδία") + " · για αλλαγές στο κείμενο, άλλαξέ το στο Word";
        }
    }

    /// <summary>«Ο αθλητής συμπληρώνει το κείμενο» is for text without fields (fields keep the text as is).</summary>
    public bool CanChooseIntroEditable => HasDocument && !HasFields;

    /// <summary>The coach changes a field from its chip: its kind, required or not, or removes it.</summary>
    public void ChangeField(FormField field, FormFieldKind? kind = null, bool? required = null, bool remove = false)
    {
        if (IsLocked)
        {
            DocumentError = LockedFieldsText;
            return;
        }
        var marker = remove ? string.Empty : FormFields.MarkerFor(kind ?? field.Kind, required ?? field.Required);
        Intro = FormFields.Replace(Intro, field.Index, marker);
    }

    internal const string LockedFieldsText =
        "Κάποιος αθλητής έχει ήδη υποβάλει το έντυπο, οπότε τα πεδία δεν αλλάζουν. Για άλλα πεδία, φτιάξε «Αντίγραφο».";

    /// <summary>«Ο αθλητής συμπληρώνει το κείμενο»: the athlete gets the text itself to edit.</summary>
    [ObservableProperty]
    public partial bool IntroEditable { get; set; }

    public ObservableCollection<FormQuestionEditor> Questions { get; } = new();

    public static IReadOnlyList<string> KindNames { get; } =
        Enum.GetValues<FormQuestionKind>().Select(FormQuestion.KindName).ToList();

    [ObservableProperty]
    public partial string? FormError { get; set; }

    [ObservableProperty]
    public partial string? InfoMessage { get; set; }

    /// <summary>A problem with the document, shown on its card.</summary>
    [ObservableProperty]
    public partial string? DocumentError { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [RelayCommand]
    private void AddQuestion()
    {
        if (IsLocked) return;
        Questions.Add(new FormQuestionEditor());
    }

    [RelayCommand]
    private void RemoveQuestion(FormQuestionEditor? q)
    {
        if (!IsLocked && q is not null) Questions.Remove(q);
    }

    [RelayCommand]
    private void MoveUp(FormQuestionEditor? q) => Move(q, -1);

    [RelayCommand]
    private void MoveDown(FormQuestionEditor? q) => Move(q, 1);

    private void Move(FormQuestionEditor? q, int by)
    {
        if (IsLocked || q is null) return;
        var i = Questions.IndexOf(q);
        var j = i + by;
        if (i < 0 || j < 0 || j >= Questions.Count) return;
        Questions.Move(i, j);
    }

    /// <summary>«Εισαγωγή από Word»: the .docx's text, keeping headings, lists and bold.</summary>
    public void ImportDocx(Stream docx)
    {
        DocumentError = null;
        InfoMessage = null;
        string markup;
        try
        {
            markup = DocxImport.ToMarkup(docx);
        }
        catch (Exception ex)
        {
            DocumentError = ex is InvalidDataException ? ex.Message : $"Το αρχείο Word δεν διαβάστηκε: {ex.Message}";
            return;
        }

        if (markup.Length == 0)
        {
            DocumentError = "Το αρχείο Word δεν έχει κείμενο.";
            return;
        }

        // The document's blanks (______, __/__/____, ☐) become fields the athlete fills in place.
        // A document without blanks is still there to be filled in: the athlete edits the text.
        var withFields = FormFields.FromBlanks(markup);
        var count = FormFields.Parse(withFields).Count;
        // Submitted copies keep their answers by field number: only a document with the same fields.
        if (IsLocked && !FormFields.Parse(withFields).SequenceEqual(FormFields.Parse(_existing?.Intro)))
        {
            DocumentError = LockedFieldsText;
            return;
        }
        void Use(string what)
        {
            Intro = count > 0 ? withFields : markup;
            IntroEditable = count == 0;
            InfoMessage = count > 0
                ? $"{what} Βρέθηκαν {(count == 1 ? "1 πεδίο" : $"{count} πεδία")}: ο αθλητής συμπληρώνει μόνο αυτά. "
                : $"{what} Ο αθλητής θα μπορεί να το συμπληρώσει (μπορείς να το αλλάξεις παρακάτω).";
        }

        if (string.IsNullOrWhiteSpace(Intro))
        {
            Use("Το κείμενο του Word μπήκε στο έντυπο.");
            return;
        }

        Confirm.Ask("Το κείμενο του Word θα αντικαταστήσει το κείμενο που έχει ήδη το έντυπο.", "Αντικατάσταση", () =>
        {
            Use("Το κείμενο αντικαταστάθηκε από το Word.");
            return Task.CompletedTask;
        });
    }

    /// <summary>The bin on the document's card.</summary>
    [RelayCommand]
    private void RemoveDocument()
    {
        DocumentError = null;
        InfoMessage = null;
        if (IsLocked && HasFields)
        {
            DocumentError = LockedFieldsText;
            return;
        }
        Confirm.Ask("Το έγγραφο θα αφαιρεθεί από το έντυπο.", "Αφαίρεση", () =>
        {
            Intro = string.Empty;
            IntroEditable = false;
            return Task.CompletedTask;
        });
    }

    [RelayCommand]
    private void Cancel() => Cancelled?.Invoke();

    [RelayCommand]
    private async Task SaveAsync()
    {
        FormError = Validate();
        if (FormError is not null) return;

        IsBusy = true;
        try
        {
            var form = new FormDefinition
            {
                Id = _existing?.Id ?? Guid.Empty,
                CoachId = _existing?.CoachId ?? _session.ProfileId ?? Guid.Empty,
                Title = Title.Trim(),
                Intro = Intro.TrimEnd(),
                IntroEditable = IntroEditable && !string.IsNullOrWhiteSpace(Intro) && !HasFields,
                Questions = Questions.Select(q => q.ToModel()).ToList(),
            };
            var saved = await _forms.SaveFormAsync(form);
            Saved?.Invoke(saved);
        }
        catch (Exception ex)
        {
            FormError = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>The first problem to fix, or null.</summary>
    internal string? Validate()
    {
        foreach (var q in Questions) q.Error = null;
        if (string.IsNullOrWhiteSpace(Title)) return "Δώσε τίτλο στο έντυπο.";
        if (Questions.Count == 0 && string.IsNullOrWhiteSpace(Intro)) return "Βάλε ένα έγγραφο από το Word ή πρόσθεσε τουλάχιστον μία ερώτηση.";
        // Submitted copies keep their answers by field number: the fields stay as they were.
        if (IsLocked && _existing is not null
            && !FormFields.Parse(_existing.Intro).SequenceEqual(FormFields.Parse(Intro)))
            return LockedFieldsText;
        foreach (var q in Questions)
        {
            if (string.IsNullOrWhiteSpace(q.Label)) q.Error = "Γράψε την ερώτηση.";
            else if (q.Kind == FormQuestionKind.Choice && q.OptionList.Count < 2) q.Error = "Γράψε τουλάχιστον δύο επιλογές, μία σε κάθε γραμμή.";
        }
        return Questions.Any(q => q.Error is not null) ? "Διόρθωσε τις ερωτήσεις με κόκκινο." : null;
    }
}

/// <summary>One question in the editor.</summary>
public sealed partial class FormQuestionEditor : ObservableObject
{
    public string Id { get; private init; } = Guid.NewGuid().ToString("N")[..8];

    [ObservableProperty]
    public partial string Label { get; set; } = string.Empty;

    /// <summary>The kind's place in <see cref="FormEditorViewModel.KindNames"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Kind), nameof(IsChoice))]
    public partial int KindIndex { get; set; }

    public FormQuestionKind Kind => (FormQuestionKind)Math.Clamp(KindIndex, 0, 4);
    public bool IsChoice => Kind == FormQuestionKind.Choice;

    [ObservableProperty]
    public partial bool Required { get; set; }

    /// <summary>«Επιλογή»: one option a line.</summary>
    [ObservableProperty]
    public partial string OptionsText { get; set; } = string.Empty;

    public List<string> OptionList =>
        OptionsText.Replace("\r", string.Empty).Split('\n').Select(o => o.Trim()).Where(o => o.Length > 0).ToList();

    [ObservableProperty]
    public partial string? Error { get; set; }

    public static FormQuestionEditor From(FormQuestion q) => new()
    {
        Id = q.Id,
        Label = q.Label,
        KindIndex = (int)q.Kind,
        Required = q.Required,
        OptionsText = string.Join('\n', q.Options),
    };

    public FormQuestion ToModel() => new()
    {
        Id = Id,
        Kind = Kind,
        Label = Label.Trim(),
        Required = Required,
        Options = IsChoice ? OptionList : new(),
    };
}
