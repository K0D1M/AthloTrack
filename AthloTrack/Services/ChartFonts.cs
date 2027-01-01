using System;
using System.IO;
using Avalonia.Platform;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using SkiaSharp;

namespace AthloTrack.Services;

/// <summary>
/// Gives the progress chart (LiveCharts) the bundled Inter typeface, which has Greek. The browser
/// head has no system fonts, so chart labels and the legend would otherwise not render.
/// </summary>
public static class ChartFonts
{
    /// <summary>Sets the chart library up once, at startup.</summary>
    public static void Register()
    {
        try
        {
            LiveCharts.Configure(config =>
            {
                config.AddSkiaSharp().AddDefaultMappers();
                if (Load("Inter-Regular.ttf") is { } inter) config.HasTextSettings(new TextSettings { DefaultTypeface = inter });
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AthloTrack] Chart setup failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static SKTypeface? Load(string file)
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri($"avares://Avalonia.Fonts.Inter/Assets/{file}"));
            // SKTypeface needs a seekable stream it can keep.
            var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            buffer.Position = 0;
            return SKTypeface.FromStream(buffer);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[AthloTrack] Chart font {file} failed to load: {ex.Message}");
            return null;
        }
    }
}
