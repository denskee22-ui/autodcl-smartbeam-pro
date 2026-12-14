using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace SmartBeam.App;

public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        string? dataDir = null;
        for (int i = 0; i < e.Args.Length - 1; i++) if (e.Args[i] == "--data") dataDir = e.Args[i + 1];
        Services = new AppServices(dataDir);
        var w = new MainWindow { DataContext = new ViewModels.ShellViewModel(Services) };
        MainWindow = w;
        w.Show();
        if (e.Args.Contains("--demo")) _ = StartDemoAsync((ViewModels.ShellViewModel)w.DataContext, e.Args);
    }

    /// <summary>Scripted demo (used for UI screenshots): optional --sim-vertical &lt;percent&gt; and --page &lt;title&gt;.</summary>
    private static async Task StartDemoAsync(ViewModels.ShellViewModel shell, string[] args)
    {
        await shell.StartDemo();
        string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (double.TryParse(Arg("--sim-vertical"), NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            shell.Page<ViewModels.LiveAimingViewModel>("Live beam aiming").SimVerticalPercent = v;
        if (Arg("--page") is { } page) shell.Navigate(page);
        if (Arg("--snapshot") is { } snap)
        {
            // Software render of the window (independent of the display/DWM) for automated UI checks.
            await Task.Delay(TimeSpan.FromSeconds(4));
            var w = Current.MainWindow!;
            var root = (System.Windows.FrameworkElement)w.Content;
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(root);
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY),
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
            var bg = new System.Windows.Media.DrawingVisual();
            using (var dc = bg.RenderOpen()) dc.DrawRectangle(w.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            rtb.Render(bg);
            rtb.Render(root);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using (var fs = File.Create(snap)) enc.Save(fs);
            if (args.Contains("--exit")) Current.Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Services?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var log = Path.Combine(Data.SmartBeamDb.DefaultDirectory, "error.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, $"[{DateTimeOffset.Now:O}] {e.Exception}\n");
        }
        catch (IOException) { }
        MessageBox.Show(e.Exception.Message, "AutoDCL SmartBeam Pro – error", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Two-way boolean negation (radio-button pairs bound to one bool).</summary>
public sealed class NegateBoolConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is not true;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => value is not true;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) => value is null ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Provenance colour: Captured / Calculated / Estimate / AI / Simulated / Technician.</summary>
public sealed class KindBrushConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) => (value?.ToString() ?? "") switch
    {
        "Captured" => new SolidColorBrush(Color.FromRgb(0x5B, 0x8D, 0xEF)),
        "Calculated" => new SolidColorBrush(Color.FromRgb(0x19, 0xD3, 0xF2)),
        "Estimate" => new SolidColorBrush(Color.FromRgb(0xC9, 0xA2, 0x27)),
        "AI" => new SolidColorBrush(Color.FromRgb(0xB3, 0x88, 0xFF)),
        "Simulated" => new SolidColorBrush(Color.FromRgb(0xFF, 0xA7, 0x26)),
        _ => new SolidColorBrush(Color.FromRgb(0x8F, 0xB8, 0x9A)),
    };
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Maps a status word (ok / warn / bad / sim / idle) to the diagnostic palette.</summary>
public sealed class StatusBrushConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c)
    {
        string key = (value?.ToString() ?? "").ToLowerInvariant() switch
        {
            "ok" or "within" or "pass" or "true" => "Ok",
            "warn" or "inconclusive" => "Warn",
            "bad" or "outside" or "invalid" or "false" => "Bad",
            "sim" => "SimAmber",
            _ => "TextMuted",
        };
        return Application.Current.Resources[key] as Brush ?? Brushes.Gray;
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
