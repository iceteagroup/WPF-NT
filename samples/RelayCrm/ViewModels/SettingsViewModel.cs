// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Windows.Input;
using RelayCrm.Data;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>A user of the Users tab: the role and the active flag are edited in the grid (Admins only).</summary>
public sealed class UserEntry : ObservableObject
{
    private readonly SettingsViewModel _owner;

    public UserEntry(UserRow row, SettingsViewModel owner)
    {
        Row = row;
        _owner = owner;
    }

    public UserRow Row { get; }

    public string Name => Row.Name;

    public string Email => Row.Email;

    public string Initials => Text.Initials(Row.Name);

    public string AvatarColor => Row.AvatarColor;

    public string OwnedText => Row.OwnedText;

    public bool CanEdit => SettingsService.CanManageUsers;

    public string Role
    {
        get => Row.Role;
        set
        {
            if (value != Row.Role && value is not null)
            {
                _owner.ChangeRole(this, value);
            }
        }
    }

    public bool Active
    {
        get => Row.Active;
        set
        {
            if (value != Row.Active)
            {
                _owner.SetActive(this, value);
            }
        }
    }
}

/// <summary>A pipeline stage of the Stages tab: the name and the probability are edited in the grid (checked as typed).</summary>
public sealed class StageEntry : ObservableObject
{
    private readonly SettingsViewModel _owner;

    public StageEntry(StageRow row, SettingsViewModel owner)
    {
        Row = row;
        _owner = owner;
    }

    public StageRow Row { get; }

    public int Order => Row.Order;

    public string Kind => Row.Kind;

    public string KindTone => Row.IsWon ? "Success" : Row.IsLost ? "Danger" : "Neutral";

    public int Deals => Row.Deals;

    public string Name
    {
        get => Row.Name;
        set
        {
            string name = (value ?? "").Trim();
            if (name.Length == 0)
            {
                Notify.Warning("Enter a name for the stage.");
                OnPropertyChanged();
                return;
            }

            if (name != Row.Name)
            {
                Row.Name = name;
                _owner.StagesChanged();
            }
        }
    }

    public string Probability
    {
        get => Row.Probability.ToString(Fmt.Culture);
        set
        {
            if (!int.TryParse((value ?? "").TrimEnd('%').Trim(), out int probability) || probability < 0 || probability > 100)
            {
                Notify.Warning("Enter a probability between 0 and 100.");
                OnPropertyChanged();
                return;
            }

            if (probability != Row.Probability)
            {
                Row.Probability = probability;
                _owner.StagesChanged();
            }
        }
    }

    public void Changed() => OnAllPropertiesChanged();
}

/// <summary>
/// Settings (the Wisej SettingsView): the profile of the signed in user, the team and their roles, the pipeline stages,
/// the tags and the demo data. Admins change everything; Managers see the users read-only; Sales do not see the users
/// and cannot change stages, tags or the demo data.
/// </summary>
public sealed class SettingsViewModel : PageViewModel
{
    private int _tabIndex;
    private string _profileName = "", _profileEmail = "", _profileColor;
    private string _usersTitle = "Team", _tagsTitle = "Tags", _newTag = "";
    private StageEntry _selectedStage;
    private TagRow _selectedTag;
    private bool _stagesDirty;
    private bool _loadingUsers;

    public SettingsViewModel()
    {
        Palette = SettingsService.AvatarPalette;
        SaveProfileCommand = new RelayCommand(SaveProfile);
        PickColorCommand = new RelayCommand(p =>
        {
            if (p is string color)
            {
                ProfileColor = color;
            }
        });
        InviteCommand = new AsyncCommand(async () =>
        {
            if (await AppDialogs.InviteUserAsync())
            {
                LoadUsers();
            }
        }, () => CanManageUsers);
        MoveUpCommand = new RelayCommand(() => MoveStage(-1), () => CanMove(-1));
        MoveDownCommand = new RelayCommand(() => MoveStage(1), () => CanMove(1));
        SaveStagesCommand = new RelayCommand(SaveStages, () => _stagesDirty);
        AddTagCommand = new RelayCommand(AddTag);
        RemoveTagCommand = new AsyncCommand(RemoveTagAsync, () => _selectedTag is not null && CanEditSettings);
        ResetDemoCommand = new AsyncCommand(ResetDemoAsync, () => CurrentUser.IsAdmin);
    }

    public override Page Page => Page.Settings;

    public int TabIndex { get => _tabIndex; set => Set(ref _tabIndex, value); }

    // Role rules.
    public bool CanManageUsers => SettingsService.CanManageUsers;

    public bool CanSeeUsers => SettingsService.CanSeeUsers;

    public bool CanEditSettings => SettingsService.CanEditSettings;

    public string UsersHint => CanManageUsers ? "Invite people, change their role, or deactivate who left the team." : "Only Admins can invite users and change roles.";

    public string StagesHint => CanEditSettings
        ? "Rename, reorder and set the win probability. Won and Lost stay last; open deals get the new probability."
        : "Only Managers and Admins can change the pipeline stages.";

    public string TagsHint => CanEditSettings
        ? "Tags label companies and contacts. Removing a tag takes it off every record."
        : "Only Managers and Admins can add and remove tags.";

    public string DemoNote => CurrentUser.IsAdmin ? "Everyone using this database sees the reset data." : "Only Admins can reset the demo data.";

    #region Profile

    public string ProfileName
    {
        get => _profileName;
        set
        {
            if (Set(ref _profileName, value ?? ""))
            {
                OnPropertyChanged(nameof(PreviewName));
                OnPropertyChanged(nameof(PreviewInitials));
                ProfileError = null;
            }
        }
    }

    public string ProfileEmail
    {
        get => _profileEmail;
        set
        {
            if (Set(ref _profileEmail, value ?? ""))
            {
                ProfileError = null;
            }
        }
    }

    private string _profileError;

    /// <summary>The error of the profile form (the Wisej ErrorProvider's message).</summary>
    public string ProfileError { get => _profileError; private set => Set(ref _profileError, value); }

    /// <summary>The avatar color; the palette button of this color shows a check mark.</summary>
    public string ProfileColor { get => _profileColor; set => Set(ref _profileColor, value); }

    public IReadOnlyList<string> Palette { get; }

    public string PreviewName => _profileName.Trim().Length == 0 ? "Your name" : _profileName.Trim();

    public string PreviewInitials => Text.Initials(_profileName.Trim());

    public string RoleText => "Role: " + CurrentUser.Role + (CurrentUser.SeesAll ? " · sees all records" : " · sees own records by default");

    public ICommand SaveProfileCommand { get; }

    public ICommand PickColorCommand { get; }

    #endregion

    public ObservableCollection<UserEntry> Users { get; } = new();

    public string UsersTitle { get => _usersTitle; private set => Set(ref _usersTitle, value); }

    public ObservableCollection<StageEntry> Stages { get; } = new();

    public StageEntry SelectedStage
    {
        get => _selectedStage;
        set
        {
            if (Set(ref _selectedStage, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public ObservableCollection<TagRow> Tags { get; } = new();

    public TagRow SelectedTag { get => _selectedTag; set => Set(ref _selectedTag, value); }

    public string TagsTitle { get => _tagsTitle; private set => Set(ref _tagsTitle, value); }

    public string NewTag { get => _newTag; set => Set(ref _newTag, value ?? ""); }

    public ICommand InviteCommand { get; }

    public ICommand MoveUpCommand { get; }

    public ICommand MoveDownCommand { get; }

    public ICommand SaveStagesCommand { get; }

    public ICommand AddTagCommand { get; }

    public ICommand RemoveTagCommand { get; }

    public ICommand ResetDemoCommand { get; }

    /// <summary>Selects the Profile tab (the user menu's "Profile").</summary>
    public void ShowProfile() => TabIndex = 0;

    public override void Refresh()
    {
        LoadProfile();
        if (CanSeeUsers)
        {
            LoadUsers();
        }

        LoadStages();
        LoadTags();
    }

    private void LoadProfile()
    {
        _profileName = CurrentUser.Name;
        _profileEmail = CurrentUser.Email;
        UserItem user = null;
        Notify.Try(() => user = LookupService.User(CurrentUser.Id), "Loading your profile");
        _profileColor = user?.AvatarColor ?? SettingsService.AvatarPalette[0];
        OnPropertyChanged(nameof(ProfileName));
        OnPropertyChanged(nameof(ProfileEmail));
        OnPropertyChanged(nameof(ProfileColor));
        OnPropertyChanged(nameof(PreviewName));
        OnPropertyChanged(nameof(PreviewInitials));
        OnPropertyChanged(nameof(RoleText));
    }

    private void SaveProfile()
    {
        string name = _profileName.Trim();
        if (name.Length == 0)
        {
            ProfileError = "Enter your name.";
            return;
        }

        string emailError = null;
        if (!Notify.Try(() => emailError = SettingsService.ValidateEmail(_profileEmail, CurrentUser.Id), "Checking the email"))
        {
            return;
        }

        if (emailError is not null)
        {
            ProfileError = emailError;
            return;
        }

        if (Notify.Try(() => SettingsService.SaveProfile(name, _profileEmail, _profileColor), "Saving your profile"))
        {
            Notify.Success("Profile saved.");
            if (CanSeeUsers)
            {
                LoadUsers();
            }
        }
    }

    #region Users

    private void LoadUsers()
    {
        List<UserRow> users = null;
        if (!Notify.Try(() => users = SettingsService.Users(), "Loading the users"))
        {
            return;
        }

        _loadingUsers = true;
        Users.Clear();
        foreach (UserRow user in users)
        {
            Users.Add(new UserEntry(user, this));
        }

        _loadingUsers = false;
        UsersTitle = $"Team ({users.Count(u => u.Active)} active)";
    }

    internal void ChangeRole(UserEntry user, string role)
    {
        if (_loadingUsers || !CanManageUsers || !Enum.TryParse(role, out UserRole value))
        {
            return;
        }

        if (Notify.Try(() => SettingsService.ChangeRole(user.Row.Id, value), "Changing the role"))
        {
            Notify.Success($"{user.Name} is now {value}.");
        }

        // The stored values (and a refused change undone).
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(LoadUsers));
    }

    internal void SetActive(UserEntry user, bool active)
    {
        if (_loadingUsers || !CanManageUsers)
        {
            return;
        }

        if (Notify.Try(() => SettingsService.SetActive(user.Row.Id, active), "Changing the user"))
        {
            Notify.Success(user.Name + (active ? " was activated." : " was deactivated."));
        }

        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(LoadUsers));
    }

    #endregion

    #region Stages

    private void LoadStages()
    {
        List<StageRow> rows = null;
        if (!Notify.Try(() => rows = SettingsService.Stages(), "Loading the stages"))
        {
            return;
        }

        BindStages(rows, 0);
        _stagesDirty = false;
    }

    private void BindStages(IList<StageRow> rows, int select)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            rows[i].Order = i + 1;
        }

        Stages.Clear();
        foreach (StageRow row in rows)
        {
            Stages.Add(new StageEntry(row, this));
        }

        SelectedStage = select >= 0 && select < Stages.Count ? Stages[select] : null;
    }

    internal void StagesChanged()
    {
        _stagesDirty = true;
        CommandManager.InvalidateRequerySuggested();
    }

    private bool CanMove(int delta)
    {
        if (!CanEditSettings || _selectedStage is null)
        {
            return false;
        }

        int index = Stages.IndexOf(_selectedStage), open = Stages.Count(s => !s.Row.IsClosed);
        return !_selectedStage.Row.IsClosed && index + delta >= 0 && index + delta < open;
    }

    private void MoveStage(int delta)
    {
        if (!CanMove(delta))
        {
            return;
        }

        List<StageRow> rows = Stages.Select(s => s.Row).ToList();
        int index = Stages.IndexOf(_selectedStage);
        StageRow stage = rows[index];
        rows.RemoveAt(index);
        rows.Insert(index + delta, stage);
        BindStages(rows, index + delta);
        StagesChanged();
    }

    private void SaveStages()
    {
        int updated = 0;
        if (Notify.Try(() => updated = SettingsService.SaveStages(Stages.Select(s => s.Row).ToList()), "Saving the stages"))
        {
            Notify.Success(updated > 0 ? $"Stages saved. {updated} open deal{(updated == 1 ? "" : "s")} got the new probability." : "Stages saved.");
            LoadStages();
        }
    }

    #endregion

    #region Tags

    private void LoadTags()
    {
        List<TagRow> tags = null;
        if (!Notify.Try(() => tags = SettingsService.Tags(), "Loading the tags"))
        {
            return;
        }

        Tags.Clear();
        foreach (TagRow tag in tags)
        {
            Tags.Add(tag);
        }

        TagsTitle = $"Tags ({tags.Count})";
    }

    private void AddTag()
    {
        string name = _newTag.Trim();
        if (name.Length == 0)
        {
            Notify.Warning("Enter a tag name.");
            return;
        }

        if (Notify.Try(() => SettingsService.AddTag(name), "Adding the tag"))
        {
            Notify.Success($"Tag \"{name}\" added.");
            NewTag = "";
            LoadTags();
        }
    }

    private async Task RemoveTagAsync()
    {
        TagRow tag = _selectedTag;
        if (tag is null || !CanEditSettings)
        {
            return;
        }

        string message = tag.Usage == 0
            ? $"Remove the tag \"{tag.Name}\"?"
            : $"Remove the tag \"{tag.Name}\"? It is taken off {tag.Companies} companies and {tag.Contacts} contacts.";
        if (await AppDialogs.ConfirmAsync("Remove tag", message, "Remove") && Notify.Try(() => SettingsService.RemoveTag(tag.Id), "Removing the tag"))
        {
            Notify.Success($"Tag \"{tag.Name}\" removed.");
            LoadTags();
        }
    }

    #endregion

    private async Task ResetDemoAsync()
    {
        if (!await AppDialogs.ConfirmAsync("Reset demo data",
            "All companies, contacts, deals, activities, tasks and users go back to the sample data. Every change made so far is lost.", "Reset"))
        {
            return;
        }

        if (Notify.Try(SettingsService.ResetDemoData, "Resetting the demo data"))
        {
            // The seeded users get the same ids again: stay signed in when the user still exists.
            CurrentUser.Refresh();
            Notify.Success("Demo data reset.");
            Navigator.Reload();
        }
    }
}
