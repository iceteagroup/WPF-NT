// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using RelayCrm.Data;
using RelayCrm.ViewModels;

namespace RelayCrm.Services;

/// <summary>
/// Shows the dialogs of the view models: a dialog view model (<see cref="DialogViewModel"/>) in its window, the
/// confirmation and message boxes, and the files the app writes. The app's implementation is Dialogs/DialogService.cs;
/// tests and snapshots can replace it.
/// </summary>
public interface IDialogService
{
    /// <summary>Shows the window of a dialog view model as a modal dialog; completes with its result.</summary>
    Task<bool?> ShowAsync(DialogViewModel dialog);

    /// <summary>Asks to confirm an action ("Delete contact?") with the action as the button text.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText);

    /// <summary>Shows a message with an OK button.</summary>
    Task MessageAsync(string title, string message);

    /// <summary>Saves a text file the user chooses a place for (the CSV export); completes with the path or null.</summary>
    Task<string> SaveTextAsync(string fileName, string text);

    /// <summary>Opens a web address in the browser.</summary>
    void OpenUrl(string url);
}

/// <summary>
/// The dialogs of Relay, as the static helpers of the Wisej dialogs (<c>ContactEditDialog.Edit</c>,
/// <c>ConfirmDialog.Ask</c>, ...): each creates the dialog's view model, loads it and shows it through
/// <see cref="Service"/>. They complete with what the Wisej helpers return.
/// </summary>
public static class AppDialogs
{
    /// <summary>The dialog service (set by the shell).</summary>
    public static IDialogService Service { get; set; }

    /// <summary>Asks to confirm an action; true when confirmed.</summary>
    public static Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK") =>
        Service?.ConfirmAsync(title, message, confirmText) ?? Task.FromResult(false);

    public static Task MessageAsync(string title, string message) => Service?.MessageAsync(title, message) ?? Task.CompletedTask;

    /// <summary>Creates or edits a contact; true when it was saved.</summary>
    public static Task<bool> EditContactAsync(int? contactId, int? companyId = null) => ShowAsync(new ContactEditViewModel(), vm => vm.Load(contactId, companyId));

    /// <summary>Creates or edits a company; true when it was saved.</summary>
    public static Task<bool> EditCompanyAsync(int? companyId) => ShowAsync(new CompanyEditViewModel(), vm => vm.Load(companyId));

    /// <summary>Creates or edits a deal; true when it was saved.</summary>
    public static Task<bool> EditDealAsync(int? dealId, int? companyId = null, int? contactId = null) =>
        ShowAsync(new DealEditViewModel(), vm => vm.Load(dealId, companyId, contactId));

    /// <summary>Creates or edits a task; true when it was saved or deleted.</summary>
    public static Task<bool> EditTaskAsync(int? taskId, int? contactId = null, int? companyId = null, int? dealId = null) =>
        ShowAsync(new TaskEditViewModel(), vm => vm.Load(taskId, contactId, companyId, dealId));

    /// <summary>Logs a call, email, meeting or note; true when it was logged.</summary>
    public static Task<bool> LogActivityAsync(int? contactId = null, int? companyId = null, int? dealId = null,
        ActivityType type = ActivityType.Call, DateTime? date = null, string subject = null, string body = null) =>
        ShowAsync(new LogActivityViewModel(), vm => vm.Load(contactId, companyId, dealId, type, date, subject, body));

    /// <summary>Asks why a deal was lost; the reason, or null when cancelled.</summary>
    public static async Task<string> AskLostReasonAsync(string dealTitle)
    {
        var vm = new LostReasonViewModel(dealTitle);
        return Service is not null && await Service.ShowAsync(vm) == true ? vm.Reason.Trim() : null;
    }

    /// <summary>Invites a user; true when one was created.</summary>
    public static Task<bool> InviteUserAsync() => ShowAsync(new InviteUserViewModel(), _ => true);

    /// <summary>Edits the advanced filter of a list; the new filter, or null when cancelled.</summary>
    public static async Task<FilterQuery> EditFilterAsync(IEnumerable<FilterField> fields, FilterQuery current)
    {
        var vm = new FilterViewModel(fields, current);
        return Service is not null && await Service.ShowAsync(vm) == true ? vm.Result : null;
    }

    /// <summary>Shows the development sign-in; true when a user signed in.</summary>
    public static Task<bool> SignInAsync() => ShowAsync(new SignInViewModel(), vm => vm.Load());

    private static async Task<bool> ShowAsync<T>(T dialog, Func<T, bool> load) where T : DialogViewModel
    {
        if (Service is null || !load(dialog))
        {
            return false;
        }

        return await Service.ShowAsync(dialog) == true;
    }
}
