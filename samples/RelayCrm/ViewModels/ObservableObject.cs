// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace RelayCrm.ViewModels;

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

    /// <summary>Raises <see cref="PropertyChanged"/> for every property (a reload).</summary>
    protected void OnAllPropertiesChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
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

    public RelayCommand(Action execute, Func<bool> canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute())
    {
    }

    public event EventHandler CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object parameter) => _canExecute?.Invoke(parameter) ?? true;

    public void Execute(object parameter) => _execute(parameter);

    /// <summary>Asks the bound controls to query <see cref="CanExecute"/> again.</summary>
    public static void Refresh() => CommandManager.InvalidateRequerySuggested();
}

/// <summary>
/// A command running an asynchronous delegate (a dialog flow): it cannot run again while it runs, and an exception is
/// reported as an error toast instead of being lost.
/// </summary>
public sealed class AsyncCommand : ICommand
{
    private readonly Func<object, Task> _execute;
    private readonly Func<object, bool> _canExecute;
    private bool _running;

    public AsyncCommand(Func<object, Task> execute, Func<object, bool> canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public AsyncCommand(Func<Task> execute, Func<bool> canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute())
    {
    }

    public event EventHandler CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object parameter) => !_running && (_canExecute?.Invoke(parameter) ?? true);

    public async void Execute(object parameter)
    {
        _running = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            await _execute(parameter);
        }
        catch (Exception ex)
        {
            Services.Notify.Error("Unexpected error: " + ex.GetBaseException().Message);
        }
        finally
        {
            _running = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Runs the command and waits for it (tests, automation actions).</summary>
    public Task ExecuteAsync(object parameter = null) => _execute(parameter);
}

/// <summary>
/// A view model that validates its fields (the Wisej <c>ErrorProvider</c>): errors are set per property and shown by the
/// controls bound to it (<see cref="INotifyDataErrorInfo"/>, Validation.ErrorTemplate of the theme).
/// </summary>
public abstract class ValidatableObject : ObservableObject, INotifyDataErrorInfo
{
    private readonly Dictionary<string, string> _errors = new();

    public event EventHandler<DataErrorsChangedEventArgs> ErrorsChanged;

    public bool HasErrors => _errors.Count > 0;

    public IEnumerable GetErrors(string propertyName) =>
        propertyName is not null && _errors.TryGetValue(propertyName, out string error) ? new[] { error } : Array.Empty<string>();

    /// <summary>The error of a property, or null.</summary>
    public string ErrorOf(string propertyName) => _errors.TryGetValue(propertyName, out string error) ? error : null;

    /// <summary>Sets (or clears, with null or "") the error of a property (ErrorProvider.SetError).</summary>
    protected void SetError(string propertyName, string error)
    {
        bool changed;
        if (string.IsNullOrEmpty(error))
        {
            changed = _errors.Remove(propertyName);
        }
        else
        {
            changed = !_errors.TryGetValue(propertyName, out string old) || old != error;
            _errors[propertyName] = error;
        }

        if (changed)
        {
            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
            OnPropertyChanged(nameof(HasErrors));
            OnPropertyChanged("Error");
        }
    }

    /// <summary>Sets a field, clears its error (as the Wisej dialogs do in TextChanged) and raises the change.</summary>
    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (!Set(ref field, value, name))
        {
            return false;
        }

        SetError(name, null);
        return true;
    }
}
