// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Microsoft.Xaml.Behaviors.Core;

namespace ThirdPartyWpf;

/// <summary>The main window (MainWindow.xaml).</summary>
public partial class MainWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="MainWindow"/> class.</summary>
    public MainWindow() => InitializeComponent();
}

/// <summary>The window's view model; its command is the package's <see cref="ActionCommand"/>.</summary>
public sealed class MainViewModel : INotifyPropertyChanged
{
    private string _message = "Not greeted yet";

    /// <summary>Initializes a new instance of the <see cref="MainViewModel"/> class.</summary>
    public MainViewModel() => GreetCommand = new ActionCommand(name => Message = $"Hello, {name}");

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets the greeting command.</summary>
    public ICommand GreetCommand { get; }

    /// <summary>Gets the number of clicks (CallMethodAction).</summary>
    public int Clicks { get; private set; }

    /// <summary>Gets the message.</summary>
    public string Message
    {
        get => _message;
        private set
        {
            _message = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Message)));
        }
    }

    /// <summary>Counts a click.</summary>
    public void Count() => Clicks++;
}
