// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using RelayCrm.Controls;
using RelayCrm.Services;
using RelayCrm.ViewModels;
using WpfNt.Windows;

namespace RelayCrm.Dialogs;

/// <summary>
/// The app's <see cref="IDialogService"/>: a dialog view model in its window (by type), shown modal over the main
/// window without a nested dispatcher frame (<c>ShowDialogAsync</c>), the confirmation and message boxes (the Wisej
/// ConfirmDialog), and the CSV files (a save file dialog).
/// </summary>
public sealed class DialogService : IDialogService
{
    private readonly Func<Window> _owner;

    public DialogService(Func<Window> owner) => _owner = owner;

    /// <summary>Raised when a dialog window is shown (the snapshots take their picture then).</summary>
    public static event EventHandler<DialogWindow> Shown;

    /// <summary>The window of a dialog view model.</summary>
    public static DialogWindow Create(DialogViewModel dialog)
    {
        DialogWindow window = dialog switch
        {
            SignInViewModel => new SignInDialog(),
            ConfirmViewModel => new ConfirmDialog(),
            ContactEditViewModel => new ContactEditDialog(),
            CompanyEditViewModel => new CompanyEditDialog(),
            DealEditViewModel => new DealEditDialog(),
            TaskEditViewModel => new TaskEditDialog(),
            LogActivityViewModel => new LogActivityDialog(),
            LostReasonViewModel => new LostReasonDialog(),
            InviteUserViewModel => new InviteUserDialog(),
            FilterViewModel => new FilterDialog(),
            DealDetailViewModel => new DealDetailDialog(),
            _ => throw new ArgumentException("No window for " + dialog.GetType().Name, nameof(dialog)),
        };
        window.DataContext = dialog;
        return window;
    }

    public async Task<bool?> ShowAsync(DialogViewModel dialog)
    {
        DialogWindow window = Create(dialog);
        Window owner = _owner();
        if (owner is not null && owner.IsVisible && owner != window)
        {
            try
            {
                window.Owner = owner;
            }
            catch (InvalidOperationException)
            {
                // WPF NT: a window without a native source cannot be an owner yet; centered by hand below.
            }

            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Loaded += (s, e) => Center(window, owner);
            window.SizeChanged += (s, e) => Center(window, owner);
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        window.ContentRendered += (s, e) => Shown?.Invoke(this, window);
        await window.ShowDialogAsync();
        return window.Result;
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText) =>
        await ShowAsync(new ConfirmViewModel(title, message, confirmText, true)) == true;

    public Task MessageAsync(string title, string message) => ShowAsync(new ConfirmViewModel(title, message, "OK", false));

    public Task<string> SaveTextAsync(string fileName, string text)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = fileName,
            DefaultExt = ".csv",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(_owner()) != true)
        {
            return Task.FromResult<string>(null);
        }

        File.WriteAllText(dialog.FileName, text, new System.Text.UTF8Encoding(true));
        return Task.FromResult(dialog.FileName);
    }

    public void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Notify.Error("Opening the website failed: " + ex.GetBaseException().Message);
        }
    }

    // Over the middle of the main window (as the Wisej StartPosition CenterParent).
    private static void Center(Window window, Window owner)
    {
        double left = double.IsNaN(owner.Left) ? 0 : owner.Left, top = double.IsNaN(owner.Top) ? 0 : owner.Top;
        window.Left = left + Math.Max(0, (owner.ActualWidth - window.ActualWidth) / 2);
        window.Top = top + Math.Max(0, (owner.ActualHeight - window.ActualHeight) / 2);
    }
}
