// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using RelayCrm.Controls;

namespace RelayCrm.Dialogs;

// The dialogs' windows: XAML over their view models (ViewModels/*DialogViewModels.cs); what is left here is the view's own.

/// <summary>Asks to confirm an action, or shows a message.</summary>
public partial class ConfirmDialog : DialogWindow
{
    public ConfirmDialog() => InitializeComponent();
}

/// <summary>The development sign-in.</summary>
public partial class SignInDialog : DialogWindow
{
    public SignInDialog()
    {
        InitializeComponent();
        Loaded += (s, e) => users.Focus();
    }

    private void users_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        (DataContext as ViewModels.SignInViewModel)?.SignInCommand.Execute(null);

    // Narrower than its columns (a phone's page): the email is left out and the name takes the rest.
    private void users_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 500;
        emailColumn.Width = narrow ? 0 : 215;
        nameColumn.Width = narrow ? Math.Max(120, e.NewSize.Width - 90 - 14) : 190;
    }
}

/// <summary>Creates or edits a contact.</summary>
public partial class ContactEditDialog : DialogWindow
{
    public ContactEditDialog()
    {
        InitializeComponent();
        Loaded += (s, e) => firstName.Focus();
    }
}

/// <summary>Creates or edits a company.</summary>
public partial class CompanyEditDialog : DialogWindow
{
    public CompanyEditDialog()
    {
        InitializeComponent();
        Loaded += (s, e) => nameBox.Focus();
    }

    // The duplicate name warning, when the name box is left (the Wisej Leave event).
    private void nameBox_LostFocus(object sender, RoutedEventArgs e) => (DataContext as ViewModels.CompanyEditViewModel)?.CheckNameCommand.Execute(null);
}

/// <summary>Creates or edits a deal.</summary>
public partial class DealEditDialog : DialogWindow
{
    public DealEditDialog()
    {
        InitializeComponent();
        Loaded += (s, e) => titleBox.Focus();
    }
}

/// <summary>Creates or edits a task.</summary>
public partial class TaskEditDialog : DialogWindow
{
    public TaskEditDialog()
    {
        InitializeComponent();
        Loaded += (s, e) => titleBox.Focus();
    }
}

/// <summary>Logs a call, email, meeting or note.</summary>
public partial class LogActivityDialog : DialogWindow
{
    public LogActivityDialog()
    {
        InitializeComponent();
        Loaded += (s, e) => subjectBox.Focus();
    }
}

/// <summary>Asks why a deal was lost.</summary>
public partial class LostReasonDialog : DialogWindow
{
    public LostReasonDialog()
    {
        InitializeComponent();
        Loaded += (s, e) => reasonBox.Focus();
    }
}

/// <summary>Invites a user.</summary>
public partial class InviteUserDialog : DialogWindow
{
    public InviteUserDialog()
    {
        InitializeComponent();
        Loaded += (s, e) => nameBox.Focus();
    }
}
