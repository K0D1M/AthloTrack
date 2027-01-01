using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using Android.Content;
using Android.Util;
using Android.Views;
using Android.Views.Autofill;
using Android.Widget;
using AthloTrack.Services;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using InputTypes = Android.Text.InputTypes;
using Rect = Android.Graphics.Rect;

namespace AthloTrack.Android.Services;

/// <summary>
/// The view around the app's own, which tells Android's autofill (and so Bitwarden and the other
/// password managers) about the login boxes: Avalonia draws them itself and never reports them.
/// The boxes are reported as «virtual» fields of this view; a value filled in goes to the box.
/// Android 9 and later.
/// </summary>
[SupportedOSPlatform("android28.0")]
public sealed class AutofillHost : FrameLayout, ILoginAutofill
{
    private readonly AutofillManager? _manager;
    /// <summary>Android knows fields by number; each field keeps its own for as long as the app runs.</summary>
    private readonly Dictionary<string, int> _numbers = new();
    private readonly List<(TextBox Box, string Id)> _watched = [];
    private LoginFields? _form;

    public AutofillHost(Context context, View app) : base(context)
    {
        _manager = context.GetSystemService(Java.Lang.Class.FromType(typeof(AutofillManager))) as AutofillManager;
        ImportantForAutofill = ImportantForAutofill.Yes;
        app.ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants;
        AddView(app, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        // The keyboard shows suggestions only for the view it types into (the app's); the fields
        // belong to this one. Sharing the number makes them the same view to autofill.
        if (AutofillId is { } id) app.AutofillId = id;
        LoginFields.Platform = this;
    }

    private bool IsOn => _manager is { IsEnabled: true };

    private int NumberOf(string fieldId)
    {
        if (!_numbers.TryGetValue(fieldId, out var number)) _numbers[fieldId] = number = _numbers.Count + 1;
        return number;
    }

    // ---- the login screen → Android ----

    public void Start(LoginFields form)
    {
        _form = form;
        Watch();
    }

    public void Refresh(LoginFields form)
    {
        // Another step is another form: what was typed in this one isn't offered for saving.
        if (IsOn) _manager!.Cancel();
        Watch();
    }

    public void Submitted(LoginFields form) { }

    public bool Focus(LoginFields form, LoginField field) => false; // the app's own box takes the focus

    public void Stop(LoginFields form, bool signedIn)
    {
        if (!ReferenceEquals(_form, form)) return;
        if (IsOn)
        {
            if (signedIn)
            {
                foreach (var field in form.Current) ReportValue(field);
                _manager!.Commit(); // the password manager may offer to save it
            }
            else
            {
                _manager!.Cancel();
            }
        }
        Unwatch();
        _form = null;
    }

    private void Watch()
    {
        Unwatch();
        if (_form is null) return;
        foreach (var field in _form.Current)
        {
            field.Box.GotFocus += OnFocus;
            field.Box.LostFocus += OnBlur;
            field.Box.TextChanged += OnText;
            _watched.Add((field.Box, field.Id));
            if (field.Box.IsFocused) OnFocus(field.Box, null);
        }
    }

    private void Unwatch()
    {
        foreach (var (box, _) in _watched)
        {
            box.GotFocus -= OnFocus;
            box.LostFocus -= OnBlur;
            box.TextChanged -= OnText;
        }
        _watched.Clear();
    }

    private LoginField? FieldOf(object? box) => _form?.Current.FirstOrDefault(f => ReferenceEquals(f.Box, box));

    private void OnFocus(object? sender, RoutedEventArgs? e)
    {
        // Once the keyboard and the layout have settled, or the suggestions open over the wrong place.
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsOn || FieldOf(sender) is not { Box.IsFocused: true } field || PixelsOf(field) is not { } at) return;
            var screen = new int[2];
            GetLocationOnScreen(screen);
            at.Offset(screen[0], screen[1]);
            _manager!.NotifyViewEntered(this, NumberOf(field.Id), at);
        }, DispatcherPriority.Background);
    }

    private void OnBlur(object? sender, RoutedEventArgs e)
    {
        if (IsOn && FieldOf(sender) is { } field) _manager!.NotifyViewExited(this, NumberOf(field.Id));
    }

    private void OnText(object? sender, TextChangedEventArgs e)
    {
        if (IsOn && FieldOf(sender) is { } field) ReportValue(field);
    }

    private void ReportValue(LoginField field) =>
        _manager!.NotifyValueChanged(this, NumberOf(field.Id), AutofillValue.ForText(field.Box.Text ?? ""));

    /// <summary>The field's place in this view, in pixels.</summary>
    private Rect? PixelsOf(LoginField field)
    {
        if (TopLevel.GetTopLevel(field.Box) is not { } top || field.BoundsIn(top) is not { } b) return null;
        var scale = top.RenderScaling;
        return new Rect((int)(b.X * scale), (int)(b.Y * scale), (int)(b.Right * scale), (int)(b.Bottom * scale));
    }

    // ---- Android → the login screen ----

    public override void OnProvideAutofillVirtualStructure(ViewStructure? structure, AutofillFlags flags)
    {
        base.OnProvideAutofillVirtualStructure(structure, flags);
        if (structure is null || AutofillId is not { } parent || _form?.Current is not { Count: > 0 } fields) return;

        var first = structure.AddChildCount(fields.Count);
        for (var i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            var at = PixelsOf(field);
            var secret = field.Kind != LoginFieldKind.Username;
            if (structure.NewChild(first + i) is not { } child) continue;
            child.SetAutofillId(parent, NumberOf(field.Id));
            child.SetId(NumberOf(field.Id), Context?.PackageName, "id", field.Id);
            child.SetClassName("android.widget.EditText");
            child.SetAutofillType(AutofillType.Text);
            child.SetAutofillHints(field.Kind switch
            {
                LoginFieldKind.Username => [AutofillHintUsername, AutofillHintEmailAddress],
                LoginFieldKind.CurrentPassword => [AutofillHintPassword],
                _ => ["newPassword"],
            });
            child.SetInputType((int)(InputTypes.ClassText | (secret ? InputTypes.TextVariationPassword : InputTypes.TextVariationEmailAddress)));
            child.Hint = AutomationProperties.GetName(field.Box) ?? field.Box.PlaceholderText;
            child.SetEnabled(true);
            child.SetFocusable(true);
            child.SetFocused(field.Box.IsFocused);
            child.SetVisibility(at is null ? ViewStates.Invisible : ViewStates.Visible);
            child.SetDataIsSensitive(secret);
            child.SetAutofillValue(AutofillValue.ForText(field.Box.Text ?? ""));
            if (at is not null) child.SetDimens(at.Left, at.Top, 0, 0, at.Width(), at.Height());
        }
    }

    public override void Autofill(SparseArray values)
    {
        if (_form is not { } form) return;
        for (var i = 0; i < values.Size(); i++)
        {
            var number = values.KeyAt(i);
            if (values.ValueAt(i) is not AutofillValue { IsText: true } value || value.TextValue is not { } text) continue;
            if (_numbers.FirstOrDefault(n => n.Value == number).Key is { } id) form.Fill(id, text);
        }
    }
}
