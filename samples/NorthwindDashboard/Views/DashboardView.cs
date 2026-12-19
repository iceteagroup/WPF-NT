// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.ViewModels;

namespace NorthwindDashboard.Views;

/// <summary>
/// Base of the dashboard areas hosted by the main window: a <see cref="UserControl"/> whose data context is its
/// <see cref="DashboardViewModel"/>.
/// </summary>
/// <remarks>
/// <para>
/// The view model loads data only from <see cref="DashboardViewModel.Refresh"/>, which runs once
/// <see cref="Dashboard"/> is assigned. Period and session changes refresh a visible view immediately; a hidden view
/// is marked stale and refreshed the next time it is shown (as the Wisej DashboardView does).
/// </para>
/// <para>
/// The responsive properties of the view (Data/responsive-profiles.json, by the view's type name) are applied by a
/// <see cref="ResponsiveLayout"/>; then <see cref="OnResponsiveProfileChanged"/> reflows the 12-column card grid named
/// <c>layout</c> (<see cref="CardLayout"/>) and lets the view finish what the properties cannot express.
/// </para>
/// </remarks>
// The views' generated fields (named elements and columns) are read by ResponsiveLayout through GetType().
[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicFields | System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.NonPublicFields)]
public class DashboardView : UserControl
{
    private DashboardContext _dashboard;
    private CardLayout _cards;
    private bool _stale;

    public DashboardView()
    {
        IsVisibleChanged += (s, e) =>
        {
            if (IsVisible && _stale)
            {
                RequestRefresh(true);
            }
        };
    }

    /// <summary>The view model (also the data context).</summary>
    public DashboardViewModel ViewModel
    {
        get => DataContext as DashboardViewModel;
        protected set => DataContext = value;
    }

    /// <summary>The session context that supplies data, the period and navigation.</summary>
    public DashboardContext Dashboard
    {
        get => _dashboard;
        set
        {
            if (_dashboard == value)
            {
                return;
            }

            Detach();
            _dashboard = value;
            ViewModel.Dashboard = value;
            Attach();
            RequestRefresh(true);
        }
    }

    /// <summary>The responsive properties of the view.</summary>
    protected ResponsiveLayout ResponsiveProperties { get; private set; }

    /// <summary>The page title shown by the shell.</summary>
    public string Title => ViewModel.Title;

    /// <summary>Whether the shell's period selector applies.</summary>
    public bool UsesPeriod => ViewModel.UsesPeriod;

    /// <summary>Brings a record into focus.</summary>
    public virtual void ShowTarget(object target) => ViewModel.ShowTarget(target);

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        if (FindName("layout") is Grid grid && grid.ColumnDefinitions.Count == 12)
        {
            _cards = new CardLayout(grid, FindName("scroller") as ScrollViewer);
        }

        ResponsiveProperties = new ResponsiveLayout(this, GetType(), GetType().Name, OnResponsiveProfileChanged);
    }

    /// <summary>Reflows the cards for the new client profile; views add what the responsive properties cannot express.</summary>
    protected virtual void OnResponsiveProfileChanged(ResponsiveProfileChangedEventArgs e) => _cards?.Apply(e.CurrentProfile);

    private void RequestRefresh(bool force)
    {
        if (_dashboard is null)
        {
            return;
        }

        if (!IsVisible && !force)
        {
            _stale = true;
            return;
        }

        _stale = false;
        ViewModel.Refresh();
        OnRefreshed();
    }

    /// <summary>Called after the view model reloaded (for view-side work such as selecting a grid row).</summary>
    protected virtual void OnRefreshed()
    {
    }

    private void Attach()
    {
        if (_dashboard is null)
        {
            return;
        }

        _dashboard.PeriodChanged += OnPeriodChanged;
        _dashboard.OrdersChanged += OnOrdersChanged;
        _dashboard.ProductsChanged += OnProductsChanged;
    }

    private void Detach()
    {
        if (_dashboard is null)
        {
            return;
        }

        _dashboard.PeriodChanged -= OnPeriodChanged;
        _dashboard.OrdersChanged -= OnOrdersChanged;
        _dashboard.ProductsChanged -= OnProductsChanged;
    }

    private void OnPeriodChanged(object sender, EventArgs e)
    {
        if (UsesPeriod)
        {
            RequestRefresh(false);
        }
    }

    private void OnOrdersChanged(object sender, EventArgs e)
    {
        if (ViewModel.RefreshOnOrdersChanged)
        {
            RequestRefresh(false);
        }
    }

    private void OnProductsChanged(object sender, EventArgs e) => RequestRefresh(false);
}
