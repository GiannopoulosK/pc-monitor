using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using PcMonitor.App.ViewModels;

namespace PcMonitor.Linux.Ui;

public partial class MainWindow : Window
{
    const int Pad = 20; // the glow's margin in the axaml

    public MainWindow() => InitializeComponent(); // for the XAML loader

    public MainWindow(MainViewModel vm) : this()
    {
        DataContext = vm;
        Icon = FanIcon.Window();
        if (Screens.Primary is { } s) // small laptop screens
        {
            Width = Math.Max(MinWidth, Math.Min(Width, s.WorkingArea.Width / s.Scaling));
            Height = Math.Max(MinHeight, Math.Min(Height, s.WorkingArea.Height / s.Scaling));
        }
        Opened += (_, _) => Shape();
        TitleBar.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || EdgeAt(e.GetPosition(this)) is not null) return;
            if (e.ClickCount == 2) Max_Click(null, e); else BeginMoveDrag(e);
        };
        Root.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && EdgeAt(e.GetPosition(this)) is { } edge) BeginResizeDrag(edge, e);
        };
        Root.PointerMoved += (_, e) => Root.Cursor = EdgeAt(e.GetPosition(this)) switch
        {
            WindowEdge.North or WindowEdge.South => new Cursor(StandardCursorType.SizeNorthSouth),
            WindowEdge.West or WindowEdge.East => new Cursor(StandardCursorType.SizeWestEast),
            WindowEdge.NorthWest => new Cursor(StandardCursorType.TopLeftCorner),
            WindowEdge.NorthEast => new Cursor(StandardCursorType.TopRightCorner),
            WindowEdge.SouthWest => new Cursor(StandardCursorType.BottomLeftCorner),
            WindowEdge.SouthEast => new Cursor(StandardCursorType.BottomRightCorner),
            _ => Cursor.Default,
        };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == WindowStateProperty || e.Property == ActualTransparencyLevelProperty) Shape();
    }

    // Round with a glow; square and edge to edge when maximized or when the desktop cannot do transparent windows.
    void Shape()
    {
        if (Glass is null) return; // during construction
        var max = WindowState is WindowState.Maximized or WindowState.FullScreen;
        var round = !max && ActualTransparencyLevel != WindowTransparencyLevel.None;
        Glass.Margin = Frame.Margin = Rim.Margin = new Thickness(round ? Pad : 0);
        Glass.CornerRadius = Frame.CornerRadius = Rim.CornerRadius = new CornerRadius(round ? 22 : 0);
        Glass.Background = new SolidColorBrush(Color.Parse(round ? "#EB1E2124" : "#1E2124"));
        Rim.IsVisible = MaxGlyph.IsVisible = !max;
        RestoreGlyph.IsVisible = max;
    }

    WindowEdge? EdgeAt(Point p)
    {
        if (WindowState != WindowState.Normal) return null;
        var grip = Frame.Margin.Left + 4;
        int x = p.X < grip ? -1 : p.X > Bounds.Width - grip ? 1 : 0, y = p.Y < grip ? -1 : p.Y > Bounds.Height - grip ? 1 : 0;
        return (x, y) switch
        {
            (-1, -1) => WindowEdge.NorthWest, (0, -1) => WindowEdge.North, (1, -1) => WindowEdge.NorthEast,
            (-1, 0) => WindowEdge.West, (1, 0) => WindowEdge.East,
            (-1, 1) => WindowEdge.SouthWest, (0, 1) => WindowEdge.South, (1, 1) => WindowEdge.SouthEast,
            _ => null,
        };
    }

    void Menu_Click(object? s, RoutedEventArgs e) => Nav.Classes.Set("slim", !Nav.Classes.Contains("slim"));
    void Min_Click(object? s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Max_Click(object? s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object? s, RoutedEventArgs e) => Close();
}
