// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.Dialogs;
using NorthwindDashboard.ViewModels;
using NorthwindDashboard.Views;

namespace NorthwindDashboard;

/// <summary>An alert of the shell (the Wisej AlertBox).</summary>
public sealed record AlertItem(string Message, ChipTone Tone);

/// <summary>
/// The shell window: hosts the views (created on first use and kept, so selections and scroll positions survive
/// navigation), follows the client profile of its width, and opens the order dialog.
/// </summary>
public partial class MainWindow : Window
{
    private readonly Dictionary<DashboardArea, DashboardView> _views = new();
    private readonly ObservableCollection<AlertItem> _alerts = new();
    private readonly ResponsiveLayout _responsive;
    private DashboardView _current;

    public MainWindow() : this(new DashboardContext(NorthwindDatabase.Instance))
    {
    }

    public MainWindow(DashboardContext dashboard)
    {
        Dashboard = dashboard;
        Shell = new ShellViewModel(dashboard);
        DataContext = Shell;
        InitializeComponent();
        alerts.ItemsSource = _alerts;

        Shell.NavigationRequested += (s, e) => ShowArea(e.Area, e.Target);
        Shell.OrderRequested += (s, order) => DashboardServices.ShowOrder(Dashboard, order);

        // The search palette (Ctrl+K, the search button): pages and periods, then customers, products, people and
        // order numbers, filtered by the view model (FilterMode = Server, as the Wisej MainPage does).
        Palette = new CommandPalette
        {
            FilterMode = CommandFilterMode.Server,
            PlaceholderText = "Search customers, products, orders or pages…",
            Width = 640
        };
        Palette.QueryChanged += (s, e) => e.Results = Shell.Results(e.Query);
        Palette.CommandExecuted += (s, e) => Shell.Execute(e.Command);
        Shell.SearchRequested += (s, query) => Palette.Show(query);
        dashboard.NavigationRequested += (s, e) => ShowArea(e.Area, e.Target);

        DashboardServices.ShowOrder = (context, order) => OrderDialog.ShowOrder(this, context, order);
        DashboardServices.Alert = ShowAlert;

        // The responsive properties of the shell (the Wisej MainPage.resx profiles): the Tablet profile turns the
        // sidebar into an icon rail, the Phone profile hides it behind the menu button.
        Responsive.Update(Width);
        _responsive = new ResponsiveLayout(this, typeof(MainWindow), "MainPage", OnResponsiveProfileChanged);
        SizeChanged += (s, e) =>
        {
            if (Responsive.ProfileForWidth(ActualWidth) != Responsive.ActiveProfile)
            {
                HideDrawer();
            }

            Responsive.Update(ActualWidth);
        };

        ShowArea(DashboardArea.Overview);
    }

    /// <summary>The session context.</summary>
    public DashboardContext Dashboard { get; }

    /// <summary>The shell's view model.</summary>
    public ShellViewModel Shell { get; }

    /// <summary>The search palette.</summary>
    public CommandPalette Palette { get; }

    /// <summary>The view shown.</summary>
    public DashboardView CurrentView => _current;

    /// <summary>Shows an area (command line and snapshots).</summary>
    public void ShowView(DashboardArea area) => ShowArea(area);

    /// <summary>Shows a message in the corner for a few seconds (the Wisej AlertBox).</summary>
    public void ShowAlert(string message, ChipTone tone)
    {
        var item = new AlertItem(message, tone);
        _alerts.Add(item);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (s, e) =>
        {
            timer.Stop();
            _alerts.Remove(item);
        };
        timer.Start();
    }

    /// <summary>Opens the Phone drawer (the menu button).</summary>
    public void OpenMenu() => menuButton_Click(menuButton, null);

    /// <summary>
    /// Completes what the responsive properties cannot express: tooltips name the rail icons while they have no text,
    /// the search entry is an icon on Tablet and Phone, and the search palette narrows to the screen.
    /// </summary>
    private void OnResponsiveProfileChanged(ResponsiveProfileChangedEventArgs e)
    {
        foreach (Button button in navigation.Children.OfType<Button>())
        {
            button.ToolTip = e.IsTablet ? button.Content : null;
        }

        searchButton.Content = e.IsDefault ? "Search…  Ctrl+K" : null;
        Palette.Width = e.IsPhone ? (int)Math.Max(200, Math.Min(640, ActualWidth - 24)) : 640;
        titleLabel.FontSize = e.IsPhone ? 18 : 20;
    }

    private void ShowArea(DashboardArea area, object target = null)
    {
        HideDrawer();
        DashboardView view = GetView(area);
        foreach (DashboardView other in _views.Values)
        {
            other.Visibility = other == view ? Visibility.Visible : Visibility.Collapsed;
        }

        _current = view;
        Shell.SetCurrent(area, view);
        if (target is not null)
        {
            view.ShowTarget(target);
        }
    }

    private static readonly MotionAnimation s_viewEnter = MotionAnimation.Parse("fade-in-up 220ms ease-out");

    // Views are created on first use and kept.
    private DashboardView GetView(DashboardArea area)
    {
        if (_views.TryGetValue(area, out DashboardView view))
        {
            return view;
        }

        view = area switch
        {
            DashboardArea.Sales => new SalesView(),
            DashboardArea.Orders => new OrdersView(),
            DashboardArea.Fulfillment => new FulfillmentView(),
            DashboardArea.Products => new ProductsView(),
            DashboardArea.Customers => new CustomersView(),
            DashboardArea.Team => new TeamView(),
            _ => new OverviewView()
        };
        // Motion: a view comes in with a short fade and rise each time it is shown (a transform of the view: no
        // layout; skipped when the user asked for reduced motion).
        Motion.SetEnter(view, s_viewEnter);
        contentPanel.Children.Add(view);
        view.Dashboard = Dashboard;
        _views.Add(area, view);
        return view;
    }

    // The subtitle (the period and its totals) is a polite live region: screen readers read it when it changes.
    private void subtitleLabel_TargetUpdated(object sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (System.Windows.Automation.Peers.AutomationPeer.ListenerExists(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged))
        {
            System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(subtitleLabel)
                ?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
        }
    }

    private void userAvatar_Click(object sender, EventArgs e) => Shell.UserCommand.Execute(null);

    // The Phone profile hides the sidebar and shows the menu button, which shows the sidebar over the page (a drawer)
    // until an area is chosen or the page is pressed outside it.
    private void menuButton_Click(object sender, RoutedEventArgs e)
    {
        if (drawerHost.Child is not null)
        {
            HideDrawer();
            return;
        }

        shell.Children.Remove(sidebar);
        sidebar.Visibility = Visibility.Visible;
        sidebar.Width = 232;
        drawerHost.Child = sidebar;
        drawerHost.Visibility = Visibility.Visible;
        drawerScrim.Visibility = Visibility.Visible;
    }

    private void HideDrawer()
    {
        if (drawerHost.Child is null)
        {
            return;
        }

        drawerHost.Child = null;
        drawerHost.Visibility = Visibility.Collapsed;
        drawerScrim.Visibility = Visibility.Collapsed;
        shell.Children.Insert(0, sidebar);
        _responsive.Apply(Responsive.ActiveProfile);
    }

    private void drawerScrim_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => HideDrawer();

}
