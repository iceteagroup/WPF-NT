// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;
using NorthwindDashboard.ViewModels;

namespace NorthwindDashboard.Dialogs;

/// <summary>Order details: status, fulfillment steps, parties, lines and totals (the Wisej Dialogs/OrderDialog).</summary>
public partial class OrderDialog : Window
{
    private readonly ResponsiveLayout _responsive;
    private readonly Window _host;

    public OrderDialog(Window host, DashboardContext context, Order order)
    {
        _host = host;
        DataContext = new OrderDialogViewModel(context, order);
        InitializeComponent();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Close, (s, e) => Close()));

        // Motion: the dialog fades and scales in (0.98 to 1) and out, as Windows 11 dialogs do. Not on Android and
        // iOS, whose windows have no opacity of their own (the dialog would fade over black).
        if (!OperatingSystem.IsAndroid() && !OperatingSystem.IsIOS())
        {
            Motion.SetEnter(this, MotionPresets.DialogIn);
            Motion.SetExit(this, MotionPresets.DialogOut);
        }

        // The Phone profile (responsive-profiles.json, "OrderDialog") stacks the parties and the totals; the dialog
        // takes the whole window.
        _responsive = new ResponsiveLayout(this, typeof(OrderDialog), nameof(OrderDialog), _ => FitProfile());
        Closed += (s, e) => _responsive.Detach();
        Model.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(OrderDialogViewModel.Steps))
            {
                FillSteps();
            }
        };
        FillSteps();
        FitProfile();
    }

    private OrderDialogViewModel Model => (OrderDialogViewModel)DataContext;

    // Ordered → Picked and packed → Shipped → Delivery due, with their states.
    private void FillSteps()
    {
        stepper.Steps.Clear();
        foreach (StepModel step in Model.Steps)
        {
            stepper.Steps.Add(new Step { Text = step.Text, Description = step.Description, State = Enum.Parse<StepState>(step.State) });
        }
    }

    /// <summary>Creates the dialog of an order over <paramref name="host"/> (not shown).</summary>
    public static OrderDialog Create(Window host, DashboardContext context, Order order)
    {
        var dialog = new OrderDialog(host, context, order);
        try
        {
            dialog.Owner = host;
        }
        catch (InvalidOperationException)
        {
            // WPF NT: a window without a Win32 source cannot be an owner yet; the dialog is centered by hand.
        }

        return dialog;
    }

    /// <summary>Shows the details of an order as a modal dialog.</summary>
    public static void ShowOrder(Window host, DashboardContext context, Order order)
    {
        if (context is null || order is null)
        {
            return;
        }

        OrderDialog dialog = Create(host, context, order);

        // Modal without a nested dispatcher frame: the same call works where a thread cannot block (a web page
        // without JavaScript Promise Integration, docs/WASM.md). Nothing follows the dialog here, so it is not awaited.
        _ = dialog.ShowDialogAsync();
    }

    // Full screen over the main window on a phone, else the designed size centered over it.
    private void FitProfile()
    {
        bool phone = Responsive.ActiveProfile == Responsive.Phone;
        double hostWidth = _host?.ActualWidth > 0 ? _host.ActualWidth : _host?.Width ?? 1600;
        double hostHeight = _host?.ActualHeight > 0 ? _host.ActualHeight : _host?.Height ?? 1000;
        double left = _host is null || double.IsNaN(_host.Left) ? 0 : _host.Left;
        double top = _host is null || double.IsNaN(_host.Top) ? 0 : _host.Top;
        Width = phone ? hostWidth : 822;
        Height = phone ? hostHeight : 642;
        Left = left + ((hostWidth - Width) / 2);
        Top = top + ((hostHeight - Height) / 2);
        body.Margin = phone ? new Thickness(16, 12, 16, 12) : new Thickness(24, 16, 24, 16);

        // Locations of the Phone profile: the sales rep under the customer, the address under both.
        salesRepAvatar.Margin = phone ? new Thickness(0, 58, 0, 0) : new Thickness(472, 6, 0, 0);
        shipToLabel.Margin = phone ? new Thickness(0, 112, 0, 0) : new Thickness(0, 58, 0, 0);
        customerAvatar.Width = phone ? Math.Min(300, hostWidth - 32) : 420;
        salesRepAvatar.Width = phone ? Math.Min(300, hostWidth - 32) : 300;
        shipToLabel.Width = phone ? hostWidth - 32 : 420;
        closeButton.VerticalAlignment = shipButton.VerticalAlignment = phone ? VerticalAlignment.Top : VerticalAlignment.Center;
        closeButton.Margin = phone ? new Thickness(0, 12, 0, 0) : new Thickness(0);
        shipButton.Margin = phone ? new Thickness(0, 12, 14, 0) : new Thickness(0, 0, 14, 0);
    }

    private void caption_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && Responsive.ActiveProfile != Responsive.Phone)
        {
            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    private void closeButton_Click(object sender, RoutedEventArgs e) => Close();

    private void customerAvatar_Click(object sender, EventArgs e)
    {
        Close();
        Model.ShowCustomer();
    }

    private void salesRepAvatar_Click(object sender, EventArgs e)
    {
        Close();
        Model.ShowSalesRep();
    }
}
