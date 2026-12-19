// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Input;
using RelayCrm.Data;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>
/// Creates or edits a contact (the Wisej ContactEditDialog): name, title, email (validated, with a duplicate warning),
/// phone, company, lifecycle stage, lead source, owner and tags.
/// </summary>
public sealed class ContactEditViewModel : DialogViewModel
{
    private int _contactId;
    private string _firstName = "", _lastName = "", _jobTitle = "", _email = "", _phone = "", _leadSource = "", _tags = "";
    private int _companyId, _ownerId;
    private LifecycleStage _stage;

    public ContactEditViewModel()
    {
        SaveCommand = new AsyncCommand(SaveAsync);
        Stages = Enum.GetValues<LifecycleStage>();
    }

    public string FirstName { get => _firstName; set { if (SetField(ref _firstName, value ?? "")) SetError(nameof(FirstName), null); } }

    public string LastName { get => _lastName; set { if (Set(ref _lastName, value ?? "")) SetError(nameof(FirstName), null); } }

    public string JobTitle { get => _jobTitle; set => Set(ref _jobTitle, value ?? ""); }

    public string Email { get => _email; set => SetField(ref _email, value ?? ""); }

    public string Phone { get => _phone; set => Set(ref _phone, value ?? ""); }

    public int CompanyId { get => _companyId; set => Set(ref _companyId, value); }

    public LifecycleStage Stage { get => _stage; set => Set(ref _stage, value); }

    public string LeadSource { get => _leadSource; set => Set(ref _leadSource, value ?? ""); }

    public int OwnerId { get => _ownerId; set => Set(ref _ownerId, value); }

    public string Tags { get => _tags; set => Set(ref _tags, value ?? ""); }

    public IReadOnlyList<ListItem> Companies { get; private set; } = [];

    public IReadOnlyList<UserItem> Owners { get; private set; } = [];

    public IReadOnlyList<LifecycleStage> Stages { get; }

    public IReadOnlyList<string> LeadSources => LookupService.LeadSources;

    /// <summary>"Existing tags: VIP, Partner, ...".</summary>
    public string TagsHint { get; private set; } = "Separate tags with commas.";

    /// <summary>The first error (shown above the buttons).</summary>
    public string Error => ErrorOf(nameof(FirstName)) ?? ErrorOf(nameof(Email));

    public ICommand SaveCommand { get; }

    /// <summary>Loads the lookups and the contact (null: a new one, in <paramref name="companyId"/>); false when it cannot be shown.</summary>
    public bool Load(int? contactId, int? companyId = null)
    {
        Contact contact = null;
        List<ListItem> companies = null;
        List<UserItem> users = null;
        List<string> tags = null;
        if (!Notify.Try(() =>
        {
            companies = LookupService.Companies();
            users = LookupService.Users(activeOnly: true);
            tags = LookupService.Tags();
            if (contactId is not null)
            {
                contact = ContactService.Get(contactId.Value);
            }
        }, "Loading the contact"))
        {
            return false;
        }

        if (contactId is not null && contact is null)
        {
            Notify.Warning("The contact no longer exists.");
            return false;
        }

        companies.Insert(0, new ListItem(0, "(No company)"));
        Companies = companies;

        // An inactive owner of an existing contact stays selectable.
        if (contact?.OwnerId is int ownerId && users.All(u => u.Id != ownerId) && LookupService.User(ownerId) is { } owner)
        {
            users.Add(owner);
        }

        users.Insert(0, new UserItem { Id = 0, Name = "(Unassigned)" });
        Owners = users;
        TagsHint = tags.Count == 0 ? "Separate tags with commas." : "Existing tags: " + string.Join(", ", tags);

        if (contact is null)
        {
            Title = "New contact";
            _stage = LifecycleStage.Lead;
            _companyId = companyId ?? 0;
            _ownerId = CurrentUser.IsSignedIn ? CurrentUser.Id : 0;
        }
        else
        {
            _contactId = contact.Id;
            Title = "Edit contact";
            _firstName = contact.FirstName ?? "";
            _lastName = contact.LastName ?? "";
            _jobTitle = contact.Title ?? "";
            _email = contact.Email ?? "";
            _phone = contact.Phone ?? "";
            _tags = contact.Tags ?? "";
            _stage = contact.Stage;
            _leadSource = contact.LeadSource ?? "";
            _companyId = contact.CompanyId ?? 0;
            _ownerId = contact.OwnerId ?? 0;
        }

        OnAllPropertiesChanged();
        return true;
    }

    private async Task SaveAsync()
    {
        if (!ContactService.HasName(_firstName, _lastName))
        {
            SetError(nameof(FirstName), "Enter a first or last name.");
            OnPropertyChanged(nameof(Error));
            return;
        }

        string email = _email.Trim();
        if (!ContactService.IsValidEmail(email))
        {
            SetError(nameof(Email), "Enter a valid email address, like name@company.com.");
            OnPropertyChanged(nameof(Error));
            return;
        }

        string usedBy = null;
        if (!Notify.Try(() => usedBy = ContactService.EmailUsedBy(email, _contactId == 0 ? null : _contactId), "Checking the email"))
        {
            return;
        }

        if (usedBy is not null && !await AppDialogs.ConfirmAsync("Email already in use", usedBy.Trim() + " already uses " + email + ". Save this contact anyway?", "Save anyway"))
        {
            return;
        }

        var contact = new Contact
        {
            Id = _contactId,
            FirstName = _firstName,
            LastName = _lastName,
            Title = _jobTitle,
            Email = email,
            Phone = _phone,
            CompanyId = _companyId == 0 ? null : _companyId,
            Stage = _stage,
            LeadSource = _leadSource,
            OwnerId = _ownerId == 0 ? null : _ownerId,
            Tags = _tags,
        };
        if (Notify.Try(() => ContactService.Save(contact), "Saving the contact"))
        {
            Notify.Success(_contactId == 0 ? "Contact created." : "Contact saved.");
            Close(true);
        }
    }
}

/// <summary>A tag of the company dialog's checked list.</summary>
public sealed class TagChoice : ObservableObject
{
    private bool _isChecked;

    public TagChoice(string name, bool isChecked)
    {
        Name = name;
        _isChecked = isChecked;
    }

    public string Name { get; }

    public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }
}

/// <summary>
/// Creates or edits a company (the Wisej CompanyEditDialog): name (required, a duplicate warning), industry, size,
/// website, phone, address, city, country, annual revenue, tags and owner.
/// </summary>
public sealed class CompanyEditViewModel : DialogViewModel
{
    private int? _companyId;
    private string _name = "", _industry = "", _size, _website = "", _phone = "", _address = "", _city = "", _country = "", _revenue = "0";
    private int? _ownerId;
    private bool _nameExists;

    public CompanyEditViewModel()
    {
        SaveCommand = new AsyncCommand(SaveAsync);
        CheckNameCommand = new RelayCommand(() => CheckDuplicate());
    }

    public string Name
    {
        get => _name;
        set
        {
            if (SetField(ref _name, value ?? ""))
            {
                NameExists = false;
            }
        }
    }

    /// <summary>"A company with this name already exists." (checked when the name box is left).</summary>
    public bool NameExists { get => _nameExists; private set => Set(ref _nameExists, value); }

    public string Industry { get => _industry; set => Set(ref _industry, value ?? ""); }

    public string Size { get => _size; set => Set(ref _size, value); }

    public string Website { get => _website; set => Set(ref _website, value ?? ""); }

    public string Phone { get => _phone; set => Set(ref _phone, value ?? ""); }

    public string Address { get => _address; set => Set(ref _address, value ?? ""); }

    public string City { get => _city; set => Set(ref _city, value ?? ""); }

    public string Country { get => _country; set => Set(ref _country, value ?? ""); }

    /// <summary>The annual revenue as typed ("87,500,000").</summary>
    public string Revenue { get => _revenue; set => SetField(ref _revenue, value ?? ""); }

    public int? OwnerId { get => _ownerId; set => Set(ref _ownerId, value); }

    public IReadOnlyList<string> Industries => LookupService.Industries;

    public IReadOnlyList<string> Sizes => LookupService.CompanySizes;

    public IReadOnlyList<UserItem> Owners { get; private set; } = [];

    public IReadOnlyList<TagChoice> TagChoices { get; private set; } = [];

    public string Error => ErrorOf(nameof(Name)) ?? ErrorOf(nameof(Revenue));

    public ICommand SaveCommand { get; }

    public ICommand CheckNameCommand { get; }

    public bool Load(int? id)
    {
        _companyId = id;
        List<UserItem> users = null;
        List<string> tags = null;
        Company company = null;
        if (!Notify.Try(() =>
        {
            users = LookupService.Users(activeOnly: true);
            tags = LookupService.Tags();
            if (id is not null)
            {
                company = CompanyService.Get(id.Value);
            }
        }, "Loading the company"))
        {
            return false;
        }

        if (id is not null && company is null)
        {
            Notify.Warning("The company no longer exists.");
            return false;
        }

        // An inactive owner stays selectable on the companies they still own.
        if (company?.OwnerId is int ownerId && users.All(u => u.Id != ownerId) && LookupService.User(ownerId) is { } owner)
        {
            users.Add(owner);
        }

        Owners = users;
        string[] selected = Text.Tags(company?.Tags);
        TagChoices = tags.Union(selected, StringComparer.OrdinalIgnoreCase)
            .Select(t => new TagChoice(t, selected.Contains(t, StringComparer.OrdinalIgnoreCase))).ToList();

        if (company is null)
        {
            Title = "New company";
            _ownerId = CurrentUser.Id;
        }
        else
        {
            Title = "Edit company";
            _name = company.Name ?? "";
            _industry = company.Industry ?? "";
            _size = company.Size;
            _website = company.Website ?? "";
            _phone = company.Phone ?? "";
            _address = company.Address ?? "";
            _city = company.City ?? "";
            _country = company.Country ?? "";
            _revenue = Math.Max(0, company.AnnualRevenue).ToString("N0", Fmt.Culture);
            _ownerId = company.OwnerId;
        }

        OnAllPropertiesChanged();
        return true;
    }

    private bool CheckDuplicate()
    {
        bool exists = false;
        Notify.Try(() => exists = CompanyService.NameExists(_name, _companyId), "Checking the name");
        NameExists = exists;
        return exists;
    }

    private async Task SaveAsync()
    {
        string name = _name.Trim();
        if (name.Length == 0)
        {
            SetError(nameof(Name), "Enter the company name.");
            OnPropertyChanged(nameof(Error));
            return;
        }

        if (!decimal.TryParse(_revenue.Trim().TrimStart('$'), System.Globalization.NumberStyles.Number, Fmt.Culture, out decimal revenue) || revenue < 0 || revenue > 2_000_000_000m)
        {
            SetError(nameof(Revenue), "Enter an amount between 0 and 2,000,000,000.");
            OnPropertyChanged(nameof(Error));
            return;
        }

        if (CheckDuplicate() && !await AppDialogs.ConfirmAsync("Duplicate name", "A company named \"" + name + "\" already exists. Save anyway?", "Save"))
        {
            return;
        }

        string website = _website.Trim();
        if (website.Length > 0 && !website.Contains("://", StringComparison.Ordinal))
        {
            website = "https://" + website;
        }

        var values = new Company
        {
            Id = _companyId ?? 0,
            Name = name,
            Industry = _industry.Trim(),
            Size = _size,
            Website = website,
            Phone = _phone.Trim(),
            Address = _address.Trim(),
            City = _city.Trim(),
            Country = _country.Trim(),
            AnnualRevenue = revenue,
            Tags = string.Join(",", TagChoices.Where(t => t.IsChecked).Select(t => t.Name)),
            OwnerId = _ownerId,
        };
        if (Notify.Try(() => CompanyService.Save(values), "Saving the company"))
        {
            Notify.Success(_companyId is null ? "Company created." : "Company saved.");
            Close(true);
        }
    }
}

/// <summary>Creates or edits a deal (the Wisej DealEditDialog): title, company, primary contact, amount, stage, expected close and owner.</summary>
public sealed class DealEditViewModel : DialogViewModel
{
    private DealInput _deal;
    private List<StageItem> _stages = new();
    private bool _loading;
    private string _dealTitle = "", _amount = "0";
    private int _companyId, _contactId, _ownerId;
    private StageItem _stage;
    private DateTime? _closeDate;
    private IReadOnlyList<ListItem> _contacts = [];

    public DealEditViewModel()
    {
        SaveCommand = new AsyncCommand(SaveAsync);
    }

    public string SaveText { get; private set; } = "Save";

    public string DealTitle { get => _dealTitle; set => SetField(ref _dealTitle, value ?? ""); }

    public IReadOnlyList<ListItem> Companies { get; private set; } = [];

    public int CompanyId
    {
        get => _companyId;
        set
        {
            if (Set(ref _companyId, value) && !_loading)
            {
                // The contact stays when it belongs to the new company.
                int contact = _contactId;
                Notify.Try(LoadContacts, "Loading the contacts");
                ContactId = Contacts.Any(c => c.Id == contact) ? contact : 0;
            }
        }
    }

    /// <summary>The contacts of the company (all of them without one).</summary>
    public IReadOnlyList<ListItem> Contacts { get => _contacts; private set => Set(ref _contacts, value); }

    public int ContactId { get => _contactId; set => Set(ref _contactId, value); }

    /// <summary>The amount as typed ("75,000").</summary>
    public string Amount { get => _amount; set => SetField(ref _amount, value ?? ""); }

    public IReadOnlyList<StageItem> Stages => _stages;

    public StageItem Stage { get => _stage; set => SetField(ref _stage, value); }

    public DateTime? CloseDate { get => _closeDate; set => SetField(ref _closeDate, value); }

    public IReadOnlyList<ListItem> Owners { get; private set; } = [];

    public int OwnerId { get => _ownerId; set => Set(ref _ownerId, value); }

    public string Error => ErrorOf(nameof(DealTitle)) ?? ErrorOf(nameof(Amount)) ?? ErrorOf(nameof(Stage)) ?? ErrorOf(nameof(CloseDate));

    public ICommand SaveCommand { get; }

    public bool Load(int? dealId, int? companyId, int? contactId) => Notify.Try(() =>
    {
        _stages = LookupService.Stages();
        if (dealId is not null)
        {
            _deal = DealService.Get(dealId.Value) ?? throw new InvalidOperationException("The deal no longer exists.");
        }
        else
        {
            // A new deal: the company of its contact, in the first stage, owned by the current user.
            if (companyId is null && contactId is not null)
            {
                companyId = DealService.CompanyOfContact(contactId.Value);
            }

            StageItem first = _stages.FirstOrDefault(s => !s.IsWon && !s.IsLost) ?? _stages.First();
            _deal = new DealInput
            {
                CompanyId = companyId,
                PrimaryContactId = contactId,
                StageId = first.Id,
                ExpectedCloseDate = DateTime.Today.AddDays(30),
                OwnerId = CurrentUser.IsSignedIn ? CurrentUser.Id : null,
            };
        }

        _loading = true;
        try
        {
            Title = dealId is null ? "New deal" : "Edit deal";
            SaveText = dealId is null ? "Create deal" : "Save";
            var companies = LookupService.Companies();
            companies.Insert(0, new ListItem(0, "(No company)"));
            Companies = companies;
            _companyId = _deal.CompanyId ?? 0;
            LoadContacts();
            _contactId = Contacts.Any(c => c.Id == (_deal.PrimaryContactId ?? 0)) ? _deal.PrimaryContactId ?? 0 : 0;
            _stage = _stages.FirstOrDefault(s => s.Id == _deal.StageId);

            // Active users, plus the current owner when inactive.
            var users = LookupService.Users().Where(u => u.Active || u.Id == _deal.OwnerId).Select(u => new ListItem(u.Id, u.Name)).ToList();
            users.Insert(0, new ListItem(0, "(Unassigned)"));
            Owners = users;
            _ownerId = _deal.OwnerId ?? 0;
            _dealTitle = _deal.Title ?? "";
            _amount = Math.Max(0, _deal.Amount).ToString("N0", Fmt.Culture);
            _closeDate = _deal.ExpectedCloseDate == default ? DateTime.Today.AddDays(30) : _deal.ExpectedCloseDate;
        }
        finally
        {
            _loading = false;
        }

        OnAllPropertiesChanged();
    }, "Loading the deal");

    private void LoadContacts()
    {
        List<ListItem> contacts = _companyId == 0 ? LookupService.Contacts() : LookupService.Contacts(_companyId);
        contacts.Insert(0, new ListItem(0, "(No contact)"));
        Contacts = contacts;
    }

    private async Task SaveAsync()
    {
        string title = _dealTitle.Trim();
        if (title.Length == 0)
        {
            SetError(nameof(DealTitle), "Enter a title.");
        }

        decimal.TryParse(_amount.Trim().TrimStart('$'), System.Globalization.NumberStyles.Number, Fmt.Culture, out decimal amount);
        if (amount <= 0 || amount > 100_000_000m)
        {
            SetError(nameof(Amount), "The amount must be greater than zero.");
        }

        if (_stage is null)
        {
            SetError(nameof(Stage), "Pick a stage.");
        }

        if (_closeDate is null)
        {
            SetError(nameof(CloseDate), "Pick the expected close date.");
        }

        OnPropertyChanged(nameof(Error));
        if (HasErrors)
        {
            return;
        }

        // Moving the deal to Lost asks why.
        string lostReason = _deal.LostReason;
        if (_stage.IsLost && (_stage.Id != _deal.StageId || string.IsNullOrEmpty(lostReason)))
        {
            lostReason = await AppDialogs.AskLostReasonAsync(title);
            if (lostReason is null)
            {
                return;
            }
        }

        bool wasWon = _deal.Id is not null && _stages.Any(s => s.Id == _deal.StageId && s.IsWon);
        _deal.Title = title;
        _deal.CompanyId = _companyId == 0 ? null : _companyId;
        _deal.PrimaryContactId = _contactId == 0 ? null : _contactId;
        _deal.Amount = amount;
        _deal.StageId = _stage.Id;
        _deal.ExpectedCloseDate = _closeDate.Value.Date;
        _deal.OwnerId = _ownerId == 0 ? null : _ownerId;
        _deal.LostReason = lostReason;
        bool isNew = _deal.Id is null;
        if (Notify.Try(() => _deal.Id = DealService.Save(_deal), "Saving the deal"))
        {
            Notify.Success(_stage.IsWon && !wasWon ? "Deal won: " + title + " · " + Fmt.Money(amount) : isNew ? "Deal created." : "Deal saved.");
            Close(true);
        }
    }
}

/// <summary>Creates or edits a task (the Wisej TaskEditDialog), optionally related to a contact, a company or a deal.</summary>
public sealed class TaskEditViewModel : DialogViewModel
{
    private int? _taskId, _contactId, _companyId, _dealId;
    private string _taskTitle = "";
    private DateTime? _dueDate = DateTime.Today.AddDays(1);
    private TaskPriority _priority = TaskPriority.Normal;
    private CrmTaskStatus _status = CrmTaskStatus.Open;
    private UserItem _assignee;

    public TaskEditViewModel()
    {
        SaveCommand = new RelayCommand(Save);
        DeleteCommand = new AsyncCommand(DeleteAsync);
    }

    public string TaskTitle { get => _taskTitle; set => SetField(ref _taskTitle, value ?? ""); }

    public DateTime? DueDate { get => _dueDate; set => SetField(ref _dueDate, value); }

    public IReadOnlyList<TaskPriority> Priorities { get; } = Enum.GetValues<TaskPriority>();

    public TaskPriority Priority { get => _priority; set => Set(ref _priority, value); }

    public IReadOnlyList<CrmTaskStatus> Statuses { get; } = Enum.GetValues<CrmTaskStatus>();

    public CrmTaskStatus Status { get => _status; set => Set(ref _status, value); }

    public IReadOnlyList<UserItem> Assignees { get; private set; } = [];

    public UserItem Assignee { get => _assignee; set => Set(ref _assignee, value); }

    /// <summary>"Related to Hanna Moreno · Bluepeak Systems".</summary>
    public string Related { get; private set; } = "Not related to a record";

    /// <summary>Whether the task exists (status and Delete show).</summary>
    public bool IsExisting => _taskId is not null;

    public string Error => ErrorOf(nameof(TaskTitle)) ?? ErrorOf(nameof(DueDate));

    public ICommand SaveCommand { get; }

    public ICommand DeleteCommand { get; }

    public bool Load(int? taskId, int? contactId, int? companyId, int? dealId)
    {
        CrmTask task = null;
        if (!Notify.Try(() =>
        {
            task = taskId is null ? null : TaskService.Load(taskId.Value);
            if (task is not null)
            {
                contactId = task.ContactId;
                companyId = task.CompanyId;
                dealId = task.DealId;
            }

            int? assigneeId = task?.AssigneeId ?? (CurrentUser.IsSignedIn ? CurrentUser.Id : null);
            Assignees = LookupService.Users().Where(u => u.Active || u.Id == assigneeId).ToList();
            _assignee = Assignees.FirstOrDefault(u => u.Id == assigneeId);
            string text = TaskService.DescribeRelated(contactId, companyId, dealId);
            Related = text.Length == 0 ? "Not related to a record" : "Related to " + text;
        }, "Loading the task"))
        {
            return false;
        }

        if (taskId is not null && task is null)
        {
            Notify.Warning("The task no longer exists.");
            return false;
        }

        _taskId = taskId;
        _contactId = contactId;
        _companyId = companyId;
        _dealId = dealId;
        if (task is null)
        {
            Title = "New task";
        }
        else
        {
            Title = "Edit task";
            _taskTitle = task.Title ?? "";
            _dueDate = task.DueDate;
            _priority = task.Priority;
            _status = task.Status;
        }

        OnAllPropertiesChanged();
        return true;
    }

    private void Save()
    {
        string title = _taskTitle.Trim();
        if (title.Length == 0)
        {
            SetError(nameof(TaskTitle), "Enter a title.");
        }

        if (_dueDate is null)
        {
            SetError(nameof(DueDate), "Pick the due date.");
        }

        OnPropertyChanged(nameof(Error));
        if (HasErrors)
        {
            return;
        }

        var task = new CrmTask
        {
            Id = _taskId ?? 0,
            Title = title,
            DueDate = _dueDate.Value.Date,
            Priority = _priority,
            Status = _status,
            AssigneeId = _assignee?.Id,
            ContactId = _contactId,
            CompanyId = _companyId,
            DealId = _dealId,
        };
        if (Notify.Try(() => TaskService.Save(task), "Saving the task"))
        {
            Notify.Success(_taskId is null ? "Task created." : "Task saved.");
            Navigator.RefreshBadges();
            Close(true);
        }
    }

    private async Task DeleteAsync()
    {
        if (_taskId is null || !await AppDialogs.ConfirmAsync("Delete task", "Delete \"" + _taskTitle.Trim() + "\"? This cannot be undone.", "Delete"))
        {
            return;
        }

        if (Notify.Try(() => TaskService.Delete(_taskId.Value), "Deleting the task"))
        {
            Notify.Success("Task deleted.");
            Navigator.RefreshBadges();
            Close(true);
        }
    }
}
