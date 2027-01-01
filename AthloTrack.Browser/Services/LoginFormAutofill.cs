using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using AthloTrack.Services;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AthloTrack.Browser.Services;

/// <summary>
/// wwwroot/login.js: real HTML fields exactly over the login boxes, so browsers and password
/// managers see a login. They follow the boxes every frame (layout, scrolling, the card's motion)
/// and disappear while anything covers them (the opening screen, a window).
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed partial class LoginFormAutofill : ILoginAutofill
{
    private readonly record struct Shown(string Kind, string Mode, Rect Bounds, double Opacity);

    private readonly Dictionary<string, Shown> _shown = new();
    private readonly Dictionary<string, string> _values = new();
    private LoginFields? _form;
    private string? _colours;
    private string? _focusWhenShown;
    private int _run;

    public static async Task LoadAsync()
    {
        try
        {
            await JSHost.ImportAsync("login", "/login.js");
            LoginFields.Platform = new LoginFormAutofill();
            MotionSettings.DevicePrefersReduced = JsReducedMotion;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AthloTrack] Login form unavailable: {ex.Message}"); // the app's own boxes work
        }
    }

    public void Start(LoginFields form)
    {
        _form = form;
        _shown.Clear();
        _values.Clear();
        _colours = null;
        // The page's events arrive outside Avalonia's dispatcher; async code (the sign-in) needs it.
        JsStart(OnInput, () => Dispatcher.UIThread.Post(() => _form?.Submit()), FontBase64());
        Follow(++_run);
    }

    public void Refresh(LoginFields form) => Update();

    public void Submitted(LoginFields form)
    {
        Update();
        JsSubmitted();
    }

    public bool Focus(LoginFields form, LoginField field)
    {
        Update();
        // Still covered (the opening screen is fading): as soon as it shows.
        _focusWhenShown = _shown.TryGetValue(field.Id, out var s) && s.Opacity > 0 && JsFocus(field.Id) ? null : field.Id;
        return true;
    }

    public void Stop(LoginFields form, bool signedIn)
    {
        if (!ReferenceEquals(_form, form)) return;
        _run++;
        _form = null;
        _focusWhenShown = null;
        JsEnd();
    }

    private void OnInput(string id, string value)
    {
        // Noted together with the change, or the next frame would put the old text back.
        Dispatcher.UIThread.Post(() =>
        {
            _values[id] = value;
            _form?.Fill(id, value);
        });
    }

    private void Follow(int run)
    {
        if (run != _run || _form is null || TopLevel.GetTopLevel(_form.View) is not { } top) return;
        Update();
        top.RequestAnimationFrame(_ => Follow(run));
    }

    /// <summary>Sends the page only what changed since the last frame.</summary>
    private void Update()
    {
        if (_form is not { } form || TopLevel.GetTopLevel(form.View) is not { } top) return;
        var fields = form.Current;

        foreach (var gone in _shown.Keys.Where(id => fields.All(f => f.Id != id)).ToList())
        {
            JsRemove(gone);
            _shown.Remove(gone);
            _values.Remove(gone);
        }

        if (fields.Count > 0) UpdateColours(form.View, fields[0].Box);

        foreach (var field in fields)
        {
            var bounds = field.BoundsIn(top);
            var mode = bounds is null ? "off" : field.IsEditable ? "box" : "text";
            var shown = new Shown(
                field.Kind switch
                {
                    LoginFieldKind.Username => "username",
                    LoginFieldKind.CurrentPassword => "current-password",
                    _ => "new-password",
                },
                mode, bounds ?? default, bounds is { } b && field.Visible is { } visible && !IsCovered(top, visible, b) ? OpacityOf(visible) : 0);
            if (mode == "off") shown = shown with { Opacity = 1 }; // clipped away by its style

            if (!_shown.TryGetValue(field.Id, out var before) || before != shown)
            {
                _shown[field.Id] = shown;
                JsPlace(field.Id, shown.Kind, AutomationProperties.GetName(field.Box) ?? field.Box.PlaceholderText ?? "",
                    field.Box.PlaceholderText ?? "", mode, shown.Bounds.X, shown.Bounds.Y, shown.Bounds.Width, shown.Bounds.Height, shown.Opacity);
            }

            var text = field.Box.Text ?? "";
            if (!_values.TryGetValue(field.Id, out var sent) || sent != text)
            {
                _values[field.Id] = text;
                JsValue(field.Id, text);
            }

            if (_focusWhenShown == field.Id && mode == "box" && shown.Opacity > 0.5 && JsFocus(field.Id)) _focusWhenShown = null;
        }
    }

    /// <summary>Something else is on top at the field's centre.</summary>
    private static bool IsCovered(TopLevel top, Visual field, Rect bounds)
    {
        if (!new Rect(top.ClientSize).Contains(bounds.Center)) return false; // scrolled away; the page clips it
        // Nothing there yet: the first frame, before the opening screen is laid out.
        if (top.InputHitTest(bounds.Center) is not Visual hit) return true;
        return !ReferenceEquals(hit, field) && !field.IsVisualAncestorOf(hit) && !hit.IsVisualAncestorOf(field);
    }

    private static double OpacityOf(Visual visual) =>
        Math.Round(visual.GetSelfAndVisualAncestors().Aggregate(1d, (o, v) => o * v.Opacity), 2);

    private void UpdateColours(Control view, TextBox box)
    {
        string Css(object? brush, string fallback) => brush is ISolidColorBrush { Color: var c }
            ? FormattableString.Invariant($"rgba({c.R},{c.G},{c.B},{c.A / 255d:0.###})") : fallback;
        object? Resource(string key) => view.TryFindResource(key, view.ActualThemeVariant, out var value) ? value : null;

        var card = Css(Resource("CardBrush"), "#fff");
        // The box may be see-through over the card; the page's field has to hide the one under it.
        var box1 = box.Background is ISolidColorBrush { Color.A: 255 } ? Css(box.Background, card) : card;
        string[] colours =
        [
            box1, Css(box.Foreground, "#1f2933"), Css(box.BorderBrush, "#8a949e"), Css(Resource("BrandPrimaryBrush"), "#1565c0"),
            Css(Resource("MutedTextBrush"), "#667085"), card,
        ];
        var key = string.Join('|', colours);
        if (key == _colours) return;
        _colours = key;
        JsColours(colours[0], colours[1], colours[2], colours[3], colours[4], colours[5], box.CornerRadius.TopLeft);
    }

    /// <summary>The app's typeface, which the page itself doesn't have.</summary>
    private static string FontBase64()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://AthloTrack/Assets/Fonts/Manrope-Regular.ttf"));
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return Convert.ToBase64String(copy.ToArray());
        }
        catch (Exception)
        {
            return "";
        }
    }

    [JSImport("start", "login")]
    private static partial void JsStart(
        [JSMarshalAs<JSType.Function<JSType.String, JSType.String>>] Action<string, string> input,
        [JSMarshalAs<JSType.Function>] Action submit, string font);

    [JSImport("colours", "login")]
    private static partial void JsColours(string bg, string fg, string border, string accent, string muted, string card, double radius);

    [JSImport("place", "login")]
    private static partial void JsPlace(string id, string kind, string label, string placeholder, string mode,
        double x, double y, double w, double h, double opacity);

    [JSImport("value", "login")]
    private static partial void JsValue(string id, string text);

    [JSImport("remove", "login")]
    private static partial void JsRemove(string id);

    [JSImport("focus", "login")]
    private static partial bool JsFocus(string id);

    [JSImport("submitted", "login")]
    private static partial void JsSubmitted();

    [JSImport("reducedMotion", "login")]
    private static partial bool JsReducedMotion();

    [JSImport("end", "login")]
    private static partial void JsEnd();
}
