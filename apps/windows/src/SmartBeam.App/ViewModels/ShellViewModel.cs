using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBeam.Core.Measurement;

namespace SmartBeam.App.ViewModels;

public abstract partial class PageViewModel : ObservableObject
{
    protected PageViewModel(ShellViewModel shell) { Shell = shell; }
    public ShellViewModel Shell { get; }
    protected AppServices S => Shell.Services;
    public abstract string Title { get; }
    public virtual void OnNavigatedTo() { }
    public virtual void OnNavigatedFrom() { }
}

public sealed record NavItem(string Title, string Glyph, string Group, Func<PageViewModel> Page);

public partial class ShellViewModel : ObservableObject
{
    public AppServices Services { get; }
    public ObservableCollection<NavItem> Nav { get; } = [];
    public ObservableCollection<string> LogLines { get; } = [];
    private readonly Dictionary<string, PageViewModel> _pages = [];

    [ObservableProperty] private PageViewModel? _current;
    [ObservableProperty] private NavItem? _selectedNav;
    [ObservableProperty] private string _connectionText = "No measuring device";
    [ObservableProperty] private string _connectionStatus = "idle";
    [ObservableProperty] private string _calibrationText = "Not calibrated";
    [ObservableProperty] private string _calibrationStatus = "bad";
    [ObservableProperty] private string _inspectionText = "No active inspection";
    [ObservableProperty] private bool _isSimulation;

    public ShellViewModel(AppServices services)
    {
        Services = services;
        Add("Dashboard", "", "Workshop", () => new DashboardViewModel(this));
        Add("Connect device", "", "Setup", () => new ConnectViewModel(this));
        Add("Vehicles", "", "Workshop", () => new VehiclesViewModel(this));
        Add("New inspection", "", "Workshop", () => new NewInspectionViewModel(this));
        Add("Calibration wizard", "", "Setup", () => new CalibrationViewModel(this));
        Add("Live beam aiming", "", "Measure", () => new LiveAimingViewModel(this));
        Add("Low / high beam analysis", "", "Measure", () => new AnalysisViewModel(this));
        Add("Left / right & before / after", "", "Measure", () => new ComparisonViewModel(this));
        Add("Beam intensity (relative)", "", "Measure", () => new IntensityViewModel(this));
        Add("Measurement history", "", "Records", () => new HistoryViewModel(this));
        Add("Diagnostic report", "", "Records", () => new ReportViewModel(this));
        Add("Devices & calibrations", "", "Setup", () => new DevicesViewModel(this));
        Add("Settings", "", "Setup", () => new SettingsViewModel(this));

        services.StateChanged += (_, _) => Application.Current?.Dispatcher.BeginInvoke(RefreshStatus);
        services.Log += (_, m) => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            LogLines.Insert(0, $"{DateTime.Now:HH:mm:ss}  {m}");
            while (LogLines.Count > 200) LogLines.RemoveAt(LogLines.Count - 1);
        });
        SelectedNav = Nav[0];
        RefreshStatus();
    }

    private void Add(string t, string g, string grp, Func<PageViewModel> f) => Nav.Add(new NavItem(t, g, grp, f));

    partial void OnSelectedNavChanged(NavItem? value)
    {
        if (value is null) return;
        Current?.OnNavigatedFrom();
        if (!_pages.TryGetValue(value.Title, out var page)) _pages[value.Title] = page = value.Page();
        Current = page;
        page.OnNavigatedTo();
    }

    public void Navigate(string title)
    {
        var item = Nav.FirstOrDefault(n => n.Title == title);
        if (item is not null) SelectedNav = item;
    }

    public T Page<T>(string title) where T : PageViewModel
    {
        var item = Nav.First(n => n.Title == title);
        if (!_pages.TryGetValue(title, out var page)) _pages[title] = page = item.Page();
        return (T)page;
    }

    public void RefreshStatus()
    {
        var s = Services;
        IsSimulation = s.Source == SourceKind.Simulator;
        (ConnectionText, ConnectionStatus) = s.Source switch
        {
            SourceKind.Simulator => ("SIMULATOR (synthetic data)", "sim"),
            SourceKind.Device when s.Link?.IsConnected == true => ($"iPhone connected · {s.Link.Status?.Model}", "ok"),
            SourceKind.Device => (s.LinkError ?? "Waiting for iPhone…", s.LinkError is null ? "warn" : "bad"),
            _ => ("No measuring device", "idle"),
        };
        if (s.Calibration is null) (CalibrationText, CalibrationStatus) = ("Not calibrated", "bad");
        else if (s.Calibration.IsExpired(DateTimeOffset.Now)) (CalibrationText, CalibrationStatus) = ("Calibration expired", "bad");
        else (CalibrationText, CalibrationStatus) = ($"Calibrated {s.Calibration.CreatedAt:HH:mm} · {(double.IsNaN(s.Calibration.ResidualRmsMm) ? "n/a" : s.Calibration.ResidualRmsMm.ToString("0.0") + " mm")}" +
            (s.Calibration.Origin == DataOrigin.Simulated ? " (simulated)" : ""), s.Calibration.IntrinsicsVerified ? "ok" : "warn");
        InspectionText = s.Inspection is null ? "No active inspection" : $"{s.Inspection.Vehicle.Display} · {s.Inspection.Rule.Name}";
    }

    [RelayCommand]
    public async Task StartDemo()
    {
        Services.UseSimulator();
        var vehicles = Page<VehiclesViewModel>("Vehicles");
        vehicles.EnsureDemoVehicle();
        var ni = Page<NewInspectionViewModel>("New inspection");
        ni.Refresh();
        ni.SelectedVehicle = ni.Vehicles.FirstOrDefault(v => v.Manufacturer.StartsWith("SIMULATED"));
        ni.StartCommand.Execute(null);
        var cal = Page<CalibrationViewModel>("Calibration wizard");
        await cal.RunAllSimulatedAsync();
        Navigate("Live beam aiming");
    }
}
