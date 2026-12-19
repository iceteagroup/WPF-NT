// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using RelayCrm.ViewModels;

namespace RelayCrm.Services;

/// <summary>The pages of the navigation bar, in its order (Alt+1 ... Alt+8).</summary>
public enum Page
{
    Dashboard,
    Contacts,
    Companies,
    Deals,
    Activities,
    Tasks,
    Reports,
    Settings,
}

/// <summary>What the view models ask of the shell: pages, records, the list a record was opened from, the badges.</summary>
public interface INavigator
{
    /// <summary>Shows a page and returns its view model.</summary>
    PageViewModel ShowPage(Page page);

    /// <summary>Shows a contact in place of the contacts list (kept to go back to it with its filters).</summary>
    void OpenContact(int contactId);

    /// <summary>Shows a company in place of the companies list.</summary>
    void OpenCompany(int companyId);

    /// <summary>Opens the deal dialog; completes with true when the deal was changed.</summary>
    Task<bool> OpenDealAsync(int dealId);

    /// <summary>Goes back to the list a record was opened from.</summary>
    void Back();

    /// <summary>Updates the overdue tasks badges.</summary>
    void RefreshBadges();

    /// <summary>Shows the dashboard again with fresh data (after the demo data was reset).</summary>
    void Reload();
}

/// <summary>
/// Navigation between pages and records, used by every view model, the dashboard drill-downs and Ctrl+K (the Wisej
/// Services/Navigator.cs; there it calls MainForm, here the shell's view model, <see cref="Shell"/>).
/// </summary>
public static class Navigator
{
    /// <summary>The shell (set by <see cref="ShellViewModel"/>); null in tests of a single view model.</summary>
    public static INavigator Shell { get; set; }

    public static PageViewModel ShowPage(Page page) => Shell?.ShowPage(page);

    public static void OpenContact(int contactId) => Shell?.OpenContact(contactId);

    public static void OpenCompany(int companyId) => Shell?.OpenCompany(companyId);

    public static Task<bool> OpenDealAsync(int dealId) => Shell?.OpenDealAsync(dealId) ?? Task.FromResult(false);

    /// <summary>Opens the deals page as a list filtered by <paramref name="filter"/> (dashboard and report drill-downs).</summary>
    public static void OpenDeals(DealFilter filter) => (ShowPage(Page.Deals) as DealsViewModel)?.ShowList(filter);

    /// <summary>Opens the contacts page with a quick filter selected.</summary>
    public static void OpenContacts(ContactQuickFilter quickFilter) => (ShowPage(Page.Contacts) as ContactsViewModel)?.SelectQuickFilter(quickFilter);

    public static void Back() => Shell?.Back();

    public static void RefreshBadges() => Shell?.RefreshBadges();

    public static void Reload() => Shell?.Reload();
}
