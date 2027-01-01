using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace AthloTrack.Services;

/// <summary>What a password manager should see a login box as.</summary>
public enum LoginFieldKind { Username, CurrentPassword, NewPassword }

/// <summary>
/// One login box. <paramref name="ShownAs"/>: where its text shows when the box itself is hidden
/// (the remembered user's email on «Καλώς ήρθες ξανά»).
/// </summary>
public sealed record LoginField(string Id, LoginFieldKind Kind, TextBox Box, Control? ShownAs = null)
{
    /// <summary>The user types in the box (not a text standing in for it).</summary>
    public bool IsEditable => Box.IsEffectivelyVisible;

    /// <summary>What is on screen for it, or null (e.g. the email while choosing a new password).</summary>
    public Visual? Visible => Box.IsEffectivelyVisible ? Box
        : ShownAs is { IsEffectivelyVisible: true } ? ShownAs : null;

    /// <summary>The box's frame (without an error message under it) in <paramref name="root"/>, with any motion.</summary>
    public Rect? BoundsIn(Visual root)
    {
        var target = Visible;
        if (ReferenceEquals(target, Box))
            target = Box.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "PART_BorderElement") ?? target;
        if (target is null || target.Bounds.Width < 1 || target.TransformToVisual(root) is not { } matrix) return null;
        return new Rect(target.Bounds.Size).TransformToAABB(matrix);
    }
}

/// <summary>
/// Avalonia draws its own text boxes, so the browser, Android and password managers (Bitwarden…)
/// don't know there is a login. A head that can tell them implements this; without one the boxes
/// work as usual. Nothing here stores or logs what is typed.
/// </summary>
public interface ILoginAutofill
{
    void Start(LoginFields form);

    /// <summary>The fields changed (another step of the card).</summary>
    void Refresh(LoginFields form);

    /// <summary>The user pressed the form's button.</summary>
    void Submitted(LoginFields form);

    /// <summary>The cursor should go to this field. True: done, the app's box needn't take the focus.</summary>
    bool Focus(LoginFields form, LoginField field);

    /// <summary>The form is gone. <paramref name="signedIn"/>: what was typed was right and may be saved.</summary>
    void Stop(LoginFields form, bool signedIn);
}

/// <summary>A screen's login boxes, for the head's <see cref="ILoginAutofill"/> while it is shown.</summary>
public sealed class LoginFields
{
    /// <summary>Set by the head at start-up (website, Android); null elsewhere.</summary>
    public static ILoginAutofill? Platform { get; set; }

    private readonly Func<IReadOnlyList<LoginField>> _fields;
    private readonly Action<LoginField, string> _fill;
    private readonly Action _submit;
    private bool _started;

    /// <param name="fill">Puts a value (typed in the browser's own field, or filled in) where it belongs.</param>
    /// <param name="signedIn">Asked when the screen goes away: was it because the form went through?</param>
    public LoginFields(Control view, Func<IReadOnlyList<LoginField>> fields, Action<LoginField, string> fill,
        Action submit, Func<bool> signedIn)
    {
        View = view;
        _fields = fields;
        _fill = fill;
        _submit = submit;
        view.AttachedToVisualTree += (_, _) =>
        {
            _started = true;
            Platform?.Start(this);
        };
        view.DetachedFromVisualTree += (_, _) =>
        {
            if (!_started) return;
            _started = false;
            Platform?.Stop(this, signedIn());
        };
    }

    public Control View { get; }

    /// <summary>The boxes of the step that shows now.</summary>
    public IReadOnlyList<LoginField> Current => _fields();

    public void Fill(string id, string value)
    {
        if (Current.FirstOrDefault(f => f.Id == id) is { } field && (field.Box.Text ?? "") != value) _fill(field, value);
    }

    public void Submit() => _submit();

    public void NotifyChanged()
    {
        if (_started) Platform?.Refresh(this);
    }

    public void NotifySubmitted()
    {
        if (_started) Platform?.Submitted(this);
    }

    public bool TryFocus(TextBox box) =>
        _started && Current.FirstOrDefault(f => ReferenceEquals(f.Box, box)) is { } field
        && Platform?.Focus(this, field) == true;
}
