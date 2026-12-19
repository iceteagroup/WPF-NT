// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using NorthwindDashboard.Controls;
using NorthwindDashboard.Data;

namespace NorthwindDashboard.ViewModels;

/// <summary>Base of the view models: property change notification.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>Sets a field and raises <see cref="PropertyChanged"/> when it changed.</summary>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(name);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A command running a delegate (the parameter is passed through).</summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action<object> _execute;
    private readonly Func<object, bool> _canExecute;

    public RelayCommand(Action<object> execute, Func<object, bool> canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public RelayCommand(Action execute) : this(_ => execute())
    {
    }

    public event EventHandler CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object parameter) => _canExecute?.Invoke(parameter) ?? true;

    public void Execute(object parameter) => _execute(parameter);
}

/// <summary>
/// What the view models ask of the user interface: the order dialog and the alert box (the Wisej <c>AlertBox</c>).
/// The shell sets them; tests and snapshots can replace them.
/// </summary>
public static class DashboardServices
{
    /// <summary>Opens the details dialog of an order.</summary>
    public static Action<DashboardContext, Order> ShowOrder { get; set; } = (_, _) => { };

    /// <summary>Shows a short message in the corner of the window.</summary>
    public static Action<string, System.Windows.Controls.ChipTone> Alert { get; set; } = (_, _) => { };
}

/// <summary>
/// Base of the view models of the dashboard areas: the session context, the page title, whether the period selector
/// applies, and the reload. The view (<see cref="Views.DashboardView"/>) calls <see cref="Refresh"/> when the context is
/// assigned, when the period or the session's orders and products change while it is visible, and when it is shown
/// again after such a change.
/// </summary>
public abstract class DashboardViewModel : ObservableObject
{
    protected DashboardViewModel()
    {
        OpenOrderCommand = new RelayCommand(p =>
        {
            Order order = p switch { Order o => o, OrderRow r => r.Order, _ => null };
            if (order is not null && Dashboard is not null)
            {
                DashboardServices.ShowOrder(Dashboard, order);
            }
        });
        NavigateCommand = new RelayCommand(p =>
        {
            if (p is DashboardArea area)
            {
                Dashboard?.Navigate(area);
            }
        });
    }

    /// <summary>The session context (data, period, navigation).</summary>
    public DashboardContext Dashboard { get; set; }

    /// <summary>The page title shown by the shell.</summary>
    public abstract string Title { get; }

    /// <summary>Whether the shell's period selector applies to this view.</summary>
    public virtual bool UsesPeriod => true;

    /// <summary>Opens the order dialog (parameter: an <see cref="Order"/> or an <see cref="OrderRow"/>).</summary>
    public ICommand OpenOrderCommand { get; }

    /// <summary>Shows another area (parameter: a <see cref="DashboardArea"/>).</summary>
    public ICommand NavigateCommand { get; }

    /// <summary>Reloads everything from <see cref="Dashboard"/>.</summary>
    public abstract void Refresh();

    /// <summary>Brings a record into focus (a customer, a product, a person, a day...); nothing by default.</summary>
    public virtual void ShowTarget(object target)
    {
    }

    /// <summary>Whether a change of the session's orders should refresh the view (the board refreshes itself).</summary>
    public virtual bool RefreshOnOrdersChanged => true;
}
