// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Input;
using RelayCrm.Data;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>Asks to confirm an action ("Delete contact?") with the action as the button text, or shows a message (the Wisej ConfirmDialog, MessageBox).</summary>
public sealed class ConfirmViewModel : DialogViewModel
{
    public ConfirmViewModel(string title, string message, string confirmText, bool canCancel)
    {
        Title = title;
        Message = message;
        ConfirmText = confirmText;
        CanCancel = canCancel;
        ConfirmCommand = new RelayCommand(() => Close(true));
    }

    public string Message { get; }

    public string ConfirmText { get; }

    /// <summary>Whether Cancel shows (a question, not a message).</summary>
    public bool CanCancel { get; }

    public ICommand ConfirmCommand { get; }
}

/// <summary>The development sign-in (the Wisej SignInDialog): one of the seeded users, no password.</summary>
public sealed class SignInViewModel : DialogViewModel
{
    private UserItem _selected;

    public SignInViewModel()
    {
        Title = "Sign in - Relay CRM";
        SignInCommand = new RelayCommand(SignIn, () => _selected is not null);
    }

    /// <summary>The active users: Admins first, then Managers, then Sales.</summary>
    public IReadOnlyList<UserItem> Users { get; private set; } = [];

    public UserItem Selected { get => _selected; set => Set(ref _selected, value); }

    public ICommand SignInCommand { get; }

    public bool Load()
    {
        List<UserItem> users = null;
        if (!Notify.Try(() => users = LookupService.Users(activeOnly: true), "Loading the users"))
        {
            return false;
        }

        if (users.Count == 0)
        {
            Notify.Error("There are no active users to sign in with.");
            return false;
        }

        Users = users.OrderBy(u => u.Role).ThenBy(u => u.Name).ToList();
        Selected = Users[0];
        return true;
    }

    private void SignIn()
    {
        if (_selected is not null && Notify.Try(() => CurrentUser.SignIn(_selected.Id), "Signing in"))
        {
            Close(true);
        }
    }
}

/// <summary>Asks why a deal was lost (the Wisej LostReasonDialog): a common reason or any text.</summary>
public sealed class LostReasonViewModel : DialogViewModel
{
    /// <summary>Common reasons offered in the list; any other text can be typed.</summary>
    public static readonly string[] CommonReasons = ["Price too high", "Chose a competitor", "No budget", "No decision / went silent", "Bad timing", "Missing features"];

    private string _reason = "";

    public LostReasonViewModel(string dealTitle)
    {
        Title = "Deal lost";
        Message = "Why was \"" + dealTitle + "\" lost?";
        SaveCommand = new RelayCommand(() =>
        {
            if (_reason.Trim().Length == 0)
            {
                SetError(nameof(Reason), "Enter or pick a reason.");
                return;
            }

            Close(true);
        });
    }

    public string Message { get; }

    public IReadOnlyList<string> Reasons => CommonReasons;

    public string Reason { get => _reason; set => SetField(ref _reason, value ?? ""); }

    public string Error => ErrorOf(nameof(Reason));

    public ICommand SaveCommand { get; }
}

/// <summary>Invites a user (the Wisej InviteUserDialog): a name, an email and a role.</summary>
public sealed class InviteUserViewModel : DialogViewModel
{
    private string _name = "", _email = "";
    private UserRole _role = UserRole.Sales;

    public InviteUserViewModel()
    {
        Title = "Invite user";
        InviteCommand = new RelayCommand(Invite);
    }

    public string Name { get => _name; set => SetField(ref _name, value ?? ""); }

    public string Email { get => _email; set => SetField(ref _email, value ?? ""); }

    public IReadOnlyList<UserRole> Roles { get; } = Enum.GetValues<UserRole>();

    public UserRole Role { get => _role; set => Set(ref _role, value); }

    public string Error => ErrorOf(nameof(Name)) ?? ErrorOf(nameof(Email));

    public ICommand InviteCommand { get; }

    private void Invite()
    {
        if (_name.Trim().Length == 0)
        {
            SetError(nameof(Name), "Enter a name.");
        }

        string emailError = null;
        if (!Notify.Try(() => emailError = SettingsService.ValidateEmail(_email), "Checking the email"))
        {
            return;
        }

        SetError(nameof(Email), emailError);
        if (HasErrors)
        {
            return;
        }

        string name = _name.Trim();
        if (Notify.Try(() => SettingsService.InviteUser(name, _email.Trim(), _role), "Inviting the user"))
        {
            Notify.Success(name + " was invited as " + _role + ".");
            Close(true);
        }
    }
}

/// <summary>Logs a call, email, meeting or note (the Wisej LogActivityDialog), prefilled with the record it relates to.</summary>
public sealed class LogActivityViewModel : DialogViewModel
{
    private int? _contactId, _companyId, _dealId;
    private ActivityType _type;
    private string _subject = "", _body = "";
    private DateTime? _date = DateTime.Now;
    private string _time = DateTime.Now.ToString("HH:mm", Fmt.Culture);
    private int _duration;

    public LogActivityViewModel()
    {
        Title = "Log activity";
        SaveCommand = new RelayCommand(Save);
    }

    public ActivityType Type
    {
        get => _type;
        set
        {
            if (Set(ref _type, value))
            {
                UpdateDuration();
            }
        }
    }

    public string Subject { get => _subject; set => SetField(ref _subject, value ?? ""); }

    public DateTime? Date { get => _date; set => SetField(ref _date, value); }

    /// <summary>The time of day ("14:30").</summary>
    public string Time { get => _time; set => SetField(ref _time, value ?? ""); }

    /// <summary>The duration in minutes (calls and meetings).</summary>
    public int Duration { get => _duration; set => Set(ref _duration, Math.Clamp(value, 0, 600)); }

    public bool HasDuration => _type is ActivityType.Call or ActivityType.Meeting;

    public string Body { get => _body; set => Set(ref _body, value ?? ""); }

    /// <summary>"Related to Owen Kaur · Summit Energy".</summary>
    public string Related { get; private set; } = "Not related to a record";

    public string Error => ErrorOf(nameof(Subject)) ?? ErrorOf(nameof(Date)) ?? ErrorOf(nameof(Time));

    public ICommand SaveCommand { get; }

    public bool Load(int? contactId, int? companyId, int? dealId, ActivityType type, DateTime? date, string subject, string body)
    {
        _contactId = contactId;
        _companyId = companyId;
        _dealId = dealId;
        _type = type;
        DateTime when = date ?? DateTime.Now;
        _date = when.Date;
        _time = when.ToString("HH:mm", Fmt.Culture);
        _subject = subject ?? "";
        _body = body ?? "";
        Notify.Try(() => Related = DescribeRelated(), "Loading the related records");
        UpdateDuration();
        OnAllPropertiesChanged();
        return true;
    }

    private string DescribeRelated()
    {
        var parts = new List<string>();
        using (IUnitOfWork uow = Store.Open())
        {
            if (_contactId is not null)
            {
                parts.Add(uow.Contacts.Query().Where(c => c.Id == _contactId).Select(c => c.FirstName + " " + c.LastName).FirstOrDefault());
            }

            if (_companyId is not null)
            {
                parts.Add(uow.Companies.Query().Where(c => c.Id == _companyId).Select(c => c.Name).FirstOrDefault());
            }

            if (_dealId is not null)
            {
                parts.Add(uow.Deals.Query().Where(d => d.Id == _dealId).Select(d => d.Title).FirstOrDefault());
            }
        }

        parts.RemoveAll(string.IsNullOrEmpty);
        return parts.Count == 0 ? "Not related to a record" : "Related to " + string.Join(" · ", parts);
    }

    private void UpdateDuration()
    {
        if (HasDuration && _duration == 0)
        {
            _duration = _type == ActivityType.Meeting ? 60 : 30;
        }
        else if (!HasDuration)
        {
            _duration = 0;
        }

        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(HasDuration));
    }

    private void Save()
    {
        string subject = _subject.Trim();
        if (subject.Length == 0)
        {
            SetError(nameof(Subject), "Enter a subject.");
        }

        if (_date is null)
        {
            SetError(nameof(Date), "Pick the date.");
        }

        if (!TimeSpan.TryParse(_time.Trim(), Fmt.Culture, out TimeSpan time) || time < TimeSpan.Zero || time >= TimeSpan.FromDays(1))
        {
            SetError(nameof(Time), "Enter a time like 14:30.");
        }

        if (HasErrors)
        {
            return;
        }

        DateTime when = _date.Value.Date + time;
        if (Notify.Try(() => ActivityLogService.Log(_type, subject, _body.Trim(), when, _duration, _contactId, _companyId, _dealId), "Saving the activity"))
        {
            Notify.Success(_type + " logged.");
            Close(true);
        }
    }
}

/// <summary>
/// The advanced filter of the lists (the Wisej FilterDialog): conditions "field operator value" combined with all or
/// any, edited by the dialog's QueryBuilder (which keeps <see cref="Query"/> in step). Applied by <see cref="QueryFilter"/>.
/// </summary>
public sealed class FilterViewModel : DialogViewModel
{
    private FilterQuery _query;

    public FilterViewModel(IEnumerable<FilterField> fields, FilterQuery current)
    {
        Title = "Advanced filter";
        Fields = fields.ToList();
        _query = new FilterQuery { MatchAll = current?.MatchAll ?? true };
        foreach (FilterRule rule in current?.Rules ?? [])
        {
            _query.Rules.Add(new FilterRule { Field = rule.Field, Operator = rule.Operator, Value = rule.Value });
        }

        ApplyCommand = new RelayCommand(() =>
        {
            Result = _query;
            Close(true);
        });
        ClearCommand = new RelayCommand(() => Query = new FilterQuery());
    }

    public IReadOnlyList<FilterField> Fields { get; }

    /// <summary>The conditions being edited.</summary>
    public FilterQuery Query { get => _query; set => Set(ref _query, value ?? new FilterQuery()); }

    /// <summary>The filter applied (Apply).</summary>
    public FilterQuery Result { get; private set; }

    public ICommand ApplyCommand { get; }

    public ICommand ClearCommand { get; }
}
