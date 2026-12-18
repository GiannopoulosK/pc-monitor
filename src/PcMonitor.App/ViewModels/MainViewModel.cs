namespace PcMonitor.App.ViewModels;

public sealed class MainViewModel : Observable
{
    private string _page = "Dashboard";

    public MainViewModel(IAppServices svc)
    {
        Dashboard = new DashboardViewModel(svc);
        AutoConfig = new AutoConfigViewModel(svc);
        Settings = new SettingsViewModel(svc);
        Navigate = new RelayCommand(p => Page = (string)p!);
    }

    public DashboardViewModel Dashboard { get; }
    public AutoConfigViewModel AutoConfig { get; }
    public SettingsViewModel Settings { get; }
    public RelayCommand Navigate { get; }

    public string Page
    {
        get => _page;
        set { if (Set(ref _page, value)) { Raise(nameof(Current)); Raise(nameof(IsDashboard)); Raise(nameof(IsAutoConfig)); Raise(nameof(IsSettings)); } }
    }

    public bool IsDashboard => Page == "Dashboard";
    public bool IsAutoConfig => Page == "AutoConfig";
    public bool IsSettings => Page == "Settings";

    public object Current => Page switch { "AutoConfig" => AutoConfig, "Settings" => Settings, _ => Dashboard };
}
