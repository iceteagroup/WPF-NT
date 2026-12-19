// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using RelayCrm.Controls;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>An item of the navigation bar (the Wisej <c>NavigationBarItem</c>): its page, text, icon and badge.</summary>
public sealed class NavItem : ObservableObject
{
    private string _badge;
    private bool _isActive;

    public NavItem(Page page, string icon)
    {
        Page = page;
        Icon = icon;
    }

    public Page Page { get; }

    public string Text => Page.ToString();

    public string Icon { get; }

    /// <summary>The badge (the InfoText of the Wisej item: the overdue tasks of Tasks).</summary>
    public string Badge { get => _badge; set => Set(ref _badge, value); }

    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
}

/// <summary>A toast of the shell (the Wisej AlertBox).</summary>
public sealed record Toast(string Message, ChipTone Tone);

/// <summary>
/// The shell (the Wisej MainForm): the navigation bar with the overdue badge, the header with the page title, Back, the
/// search box (Ctrl+K command palette), the New menu, the notifications and the user menu, the page shown, and the
/// toasts. Pages are created when they are selected (as Wisej does); the list a record was opened from is kept to go
/// back to it with its filters.
/// </summary>
public sealed class ShellViewModel : ObservableObject, INavigator
{
    private PageViewModel _current;
    private PageViewModel _list;
    private Page _page;
    private string _notifications = "";
    private string _notificationsToolTip = "No new notifications";
    private string _userInitials = "?", _userName = "", _userToolTip = "";

    public ShellViewModel()
    {
        Items =
        [
            new NavItem(Page.Dashboard, "speedometer2"),
            new NavItem(Page.Contacts, "person"),
            new NavItem(Page.Companies, "building"),
            new NavItem(Page.Deals, "briefcase"),
            new NavItem(Page.Activities, "calendar-event"),
            new NavItem(Page.Tasks, "check2-square"),
            new NavItem(Page.Reports, "bar-chart"),
            new NavItem(Page.Settings, "gear"),
        ];
        Navigator.Shell = this;
        Notify.Sink = ShowToast;

        NavigateCommand = new RelayCommand(p =>
        {
            if (p is Page page || (p is string s && Enum.TryParse(s, true, out page)))
            {
                ShowPage(page);
            }
        });
        BackCommand = new RelayCommand(Back, () => CanGoBack);
        RefreshCommand = new RelayCommand(RefreshPage);
        NewContactCommand = new AsyncCommand(async () => RefreshAfter(await AppDialogs.EditContactAsync(null)));
        NewCompanyCommand = new AsyncCommand(async () => RefreshAfter(await AppDialogs.EditCompanyAsync(null)));
        NewDealCommand = new AsyncCommand(async () => RefreshAfter(await AppDialogs.EditDealAsync(null)));
        NewTaskCommand = new AsyncCommand(async () => RefreshAfter(await AppDialogs.EditTaskAsync(null)));
        LogActivityCommand = new AsyncCommand(async () => RefreshAfter(await AppDialogs.LogActivityAsync()));
        NotificationsCommand = new AsyncCommand(ShowNotificationsAsync);
        ProfileCommand = new RelayCommand(() => (ShowPage(Page.Settings) as SettingsViewModel)?.ShowProfile());
        SettingsCommand = new RelayCommand(() => ShowPage(Page.Settings));
        AboutCommand = new AsyncCommand(() => AppDialogs.MessageAsync("About Relay",
            "Relay CRM\n\nThe Wisej.NET 4.2 edition of the Relay sample CRM, rebuilt with WPF NT: XAML views, view models and the modern controls.\n"
            + "Data: " + Data.RelayDbContext.DatabasePath + "\n\nAll names and companies are fictional."));
        SignOutCommand = new AsyncCommand(SignOutAsync);
        PageShortcutCommand = new RelayCommand(p =>
        {
            if (int.TryParse(p as string, out int index) && index >= 1 && index <= Items.Count)
            {
                ShowPage(Items[index - 1].Page);
            }
        });
        CurrentUser.Changed += (s, e) => UpdateUser();
    }

    /// <summary>The navigation items.</summary>
    public IReadOnlyList<NavItem> Items { get; }

    /// <summary>The page shown (a list, a record, the dashboard...).</summary>
    public PageViewModel Current
    {
        get => _current;
        private set
        {
            if (Set(ref _current, value))
            {
                OnPropertyChanged(nameof(Title));
                OnPropertyChanged(nameof(CanGoBack));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>The selected navigation item.</summary>
    public Page Page
    {
        get => _page;
        private set
        {
            Set(ref _page, value);
            foreach (NavItem item in Items)
            {
                item.IsActive = item.Page == value;
            }

            OnPropertyChanged(nameof(Title));
        }
    }

    /// <summary>The header's title: the selected navigation item.</summary>
    public string Title => Page.ToString();

    /// <summary>Whether Back shows (a record opened from its list).</summary>
    public bool CanGoBack => _list is not null;

    /// <summary>The number on the notifications button (overdue tasks).</summary>
    public string Notifications { get => _notifications; private set => Set(ref _notifications, value); }

    public string NotificationsToolTip { get => _notificationsToolTip; private set => Set(ref _notificationsToolTip, value); }

    public string UserInitials { get => _userInitials; private set => Set(ref _userInitials, value); }

    public string UserName { get => _userName; private set => Set(ref _userName, value); }

    public string UserToolTip { get => _userToolTip; private set => Set(ref _userToolTip, value); }

    /// <summary>The toasts shown in the corner.</summary>
    public ObservableCollection<Toast> Toasts { get; } = new();

    /// <summary>Raised when the user signed out and did not sign in again: the app ends.</summary>
    public event EventHandler ShutdownRequested;

    public ICommand NavigateCommand { get; }

    public ICommand BackCommand { get; }

    public ICommand RefreshCommand { get; }

    public ICommand NewContactCommand { get; }

    public ICommand NewCompanyCommand { get; }

    public ICommand NewDealCommand { get; }

    public ICommand NewTaskCommand { get; }

    public ICommand LogActivityCommand { get; }

    public ICommand NotificationsCommand { get; }

    public ICommand ProfileCommand { get; }

    public ICommand SettingsCommand { get; }

    public ICommand AboutCommand { get; }

    public ICommand SignOutCommand { get; }

    /// <summary>Alt+1 ... Alt+8: the pages in the order of the navigation bar (parameter "1" ... "8").</summary>
    public ICommand PageShortcutCommand { get; }

    /// <summary>Shows the first page (the dashboard, or the --view page) once the user is signed in.</summary>
    public void Start(Page page = Page.Dashboard)
    {
        UpdateUser();
        RefreshBadges();
        ShowPage(page);
    }

    #region Navigation (INavigator)

    public PageViewModel ShowPage(Page page)
    {
        _list = null;
        PageViewModel view = page switch
        {
            Page.Contacts => new ContactsViewModel(),
            Page.Companies => new CompaniesViewModel(),
            Page.Deals => new DealsViewModel(),
            Page.Activities => new ActivitiesViewModel(),
            Page.Tasks => new TasksViewModel(),
            Page.Reports => new ReportsViewModel(),
            Page.Settings => new SettingsViewModel(),
            _ => new DashboardViewModel(),
        };
        Page = page;
        view.Refresh();
        Current = view;
        view.OnShown();
        return view;
    }

    public void OpenContact(int contactId)
    {
        var detail = new ContactDetailViewModel();
        detail.Load(contactId);
        ShowDetail(detail);
    }

    public void OpenCompany(int companyId)
    {
        var detail = new CompanyDetailViewModel();
        detail.Load(companyId);
        ShowDetail(detail);
    }

    public async Task<bool> OpenDealAsync(int dealId)
    {
        var dialog = new DealDetailViewModel();
        dialog.Load(dealId);
        if (AppDialogs.Service is not null)
        {
            await AppDialogs.Service.ShowAsync(dialog);
        }

        // The page the dialog asked for (a company, a contact) opens once it is closed.
        dialog.AfterClose?.Invoke();
        return dialog.Changed;
    }

    public void Back()
    {
        if (_list is not null)
        {
            PageViewModel list = _list;
            _list = null;
            Current = list;
            list.Refresh();
        }
        else
        {
            ShowPage(Page);
        }
    }

    // A record in place of its list: the list (of the same page) is kept to come back to it with its filters.
    private void ShowDetail(PageViewModel detail)
    {
        if (Page != detail.Page || _current is null)
        {
            _list = null;
            Page = detail.Page;
        }
        else if (_list is null && !_current.IsDetail)
        {
            _list = _current;
        }

        Current = detail;
        OnPropertyChanged(nameof(CanGoBack));
    }

    public void RefreshBadges()
    {
        if (!CurrentUser.IsSignedIn)
        {
            return;
        }

        int overdue = 0;
        Notify.Try(() => overdue = TaskService.OverdueCount(CurrentUser.Id), "Loading the overdue tasks");
        Items[(int)Page.Tasks].Badge = overdue > 0 ? overdue.ToString(Fmt.Culture) : null;
        Notifications = overdue > 0 ? overdue.ToString(Fmt.Culture) : null;
        NotificationsToolTip = overdue > 0 ? overdue + " overdue tasks" : "No new notifications";
    }

    public void Reload()
    {
        // After the current command: the page that asked for it is replaced.
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _list = null;
            UpdateUser();
            RefreshBadges();
            ShowPage(Page.Dashboard);
        }));
    }

    #endregion

    #region Search (command palette)

    /// <summary>The results of the search palette for a query: pages, then contacts, companies and deals.</summary>
    public IEnumerable<PaletteCommand> Search(string query)
    {
        List<SearchResult> results = [];
        Notify.Try(() => results = SearchService.Search(query, 40), "Searching");
        return results.Select(r => new PaletteCommand
        {
            Text = r.Text,
            Description = r.Description,
            Icon = Glyphs.Svg(r.Icon),
            Category = r.Kind == SearchKind.Page ? "Pages" : r.Kind == SearchKind.Company ? "Companies" : r.Kind + "s",
            Tag = r,
        }).ToList();
    }

    /// <summary>Opens what a search result names.</summary>
    public async void Execute(PaletteCommand command)
    {
        if (command?.Tag is not SearchResult result)
        {
            return;
        }

        switch (result.Kind)
        {
            case SearchKind.Page:
                if (Enum.TryParse(result.Target.Replace("View", ""), out Page page))
                {
                    ShowPage(page);
                }

                break;
            case SearchKind.Contact:
                OpenContact(result.Id);
                break;
            case SearchKind.Company:
                OpenCompany(result.Id);
                break;
            case SearchKind.Deal:
                RefreshAfter(await OpenDealAsync(result.Id));
                break;
        }
    }

    #endregion

    // Reloads the current page after a dialog changed data.
    private void RefreshAfter(bool changed)
    {
        if (changed)
        {
            _current?.Refresh();
            RefreshBadges();
        }
    }

    private void RefreshPage()
    {
        _current?.Refresh();
        RefreshBadges();
        Notify.Info("Refreshed.");
    }

    private void UpdateUser()
    {
        if (!CurrentUser.IsSignedIn)
        {
            return;
        }

        UserInitials = CurrentUser.Initials;
        UserName = CurrentUser.Name;
        UserToolTip = CurrentUser.Name + " · " + CurrentUser.Role + "\n" + CurrentUser.Email;
    }

    private async Task ShowNotificationsAsync()
    {
        int overdue = 0;
        if (!Notify.Try(() => overdue = TaskService.OverdueCount(CurrentUser.Id), "Loading the notifications"))
        {
            return;
        }

        if (overdue == 0)
        {
            Notify.Info("No new notifications.");
            return;
        }

        if (await AppDialogs.ConfirmAsync("Notifications", $"You have {overdue} overdue task{(overdue == 1 ? "" : "s")}.\n\nOpen your tasks now?", "Open tasks"))
        {
            ShowPage(Page.Tasks);
        }
    }

    private async Task SignOutAsync()
    {
        CurrentUser.SignOut();
        if (!await AppDialogs.SignInAsync())
        {
            ShutdownRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        _list = null;
        UpdateUser();
        RefreshBadges();
        ShowPage(Page.Dashboard);
    }

    private void ShowToast(string message, ChipTone tone, int milliseconds)
    {
        var toast = new Toast(message, tone);
        Toasts.Add(toast);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (s, e) =>
        {
            timer.Stop();
            Toasts.Remove(toast);
        };
        timer.Start();
    }
}
