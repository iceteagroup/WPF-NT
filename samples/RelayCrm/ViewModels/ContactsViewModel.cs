// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Input;
using RelayCrm.Data;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>
/// The contacts list (the Wisej ContactsView): search, quick filters with counts, the advanced filter, CSV export and
/// row actions (log a call or an email, edit, delete). The rows are a collection view over every contact, filtered in
/// memory by the search, the advanced filter and the quick filter, and sorted by the grid's headers.
/// </summary>
public sealed class ContactsViewModel : PageViewModel
{
    private readonly ObservableCollection<ContactRow> _all = new();
    private ContactQuickFilter _quickFilter;
    private FilterQuery _advanced = new();
    private FilterField[] _fields;
    private string _search = "";
    private ContactRow _selected;
    private string _countText = "0 contacts";
    private HashSet<ContactRow> _searched = new();

    public ContactsViewModel()
    {
        Rows = new ListCollectionView(_all) { Filter = o => _searched.Contains((ContactRow)o) && ContactService.InQuickFilter((ContactRow)o, _quickFilter) };
        QuickFilters = ["All", "Leads", "Prospects", "Customers", "My contacts"];
        QuickFilterCounts = new ObservableCollection<int>(new int[QuickFilters.Count]);
        _quickFilter = ContactService.DefaultQuickFilter;

        NewCommand = new AsyncCommand(async () =>
        {
            if (await AppDialogs.EditContactAsync(null))
            {
                Refresh();
            }
        });
        OpenCommand = new RelayCommand(p => Open(p as ContactRow ?? Selected));
        EditCommand = new AsyncCommand(async p =>
        {
            if ((p as ContactRow ?? Selected) is { } row && await AppDialogs.EditContactAsync(row.Id))
            {
                Refresh();
            }
        }, _ => Selected is not null);
        DeleteCommand = new AsyncCommand(p => DeleteAsync(p as ContactRow ?? Selected), _ => Selected is not null);
        LogCallCommand = new AsyncCommand(async () =>
        {
            if (Selected is { } row && await AppDialogs.LogActivityAsync(row.Id, row.CompanyId, null, ActivityType.Call, null, "Call with " + row.FullName))
            {
                Refresh();
            }
        }, () => Selected is not null);
        LogEmailCommand = new AsyncCommand(async () =>
        {
            if (Selected is { } row && await AppDialogs.LogActivityAsync(row.Id, row.CompanyId, null, ActivityType.Email, null, "Email to " + row.FullName))
            {
                Refresh();
            }
        }, () => Selected is not null);
        FilterCommand = new AsyncCommand(async () =>
        {
            FilterQuery query = await AppDialogs.EditFilterAsync(Fields, _advanced);
            if (query is not null)
            {
                _advanced = query;
                ApplyFilters();
            }
        });
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        ExportCommand = new AsyncCommand(() => CsvExport.SaveAsync(Rows.Cast<ContactRow>().ToList(), "contacts.csv",
            new CsvColumn<ContactRow>("Name", r => r.FullName), new CsvColumn<ContactRow>("Job title", r => r.Title),
            new CsvColumn<ContactRow>("Company", r => r.Company), new CsvColumn<ContactRow>("Email", r => r.Email),
            new CsvColumn<ContactRow>("Phone", r => r.Phone), new CsvColumn<ContactRow>("Stage", r => r.Stage),
            new CsvColumn<ContactRow>("Owner", r => r.Owner), new CsvColumn<ContactRow>("Last contacted", r => r.LastContactedText)));
    }

    public override Page Page => Page.Contacts;

    /// <summary>The contacts shown: a collection view filtered and sorted in memory.</summary>
    public ListCollectionView Rows { get; }

    /// <summary>The captions of the quick filters (All, Leads, Prospects, Customers, My contacts).</summary>
    public IReadOnlyList<string> QuickFilters { get; }

    /// <summary>How many contacts each quick filter shows with the search and the advanced filter.</summary>
    public ObservableCollection<int> QuickFilterCounts { get; }

    /// <summary>The quick filter (the index of <see cref="ContactQuickFilter"/>).</summary>
    public int QuickFilterIndex
    {
        get => (int)_quickFilter;
        set
        {
            if (value >= 0 && value != (int)_quickFilter)
            {
                _quickFilter = (ContactQuickFilter)value;
                ApplyFilters();
            }
        }
    }

    /// <summary>The search text: name, title, company, email, phone or tag.</summary>
    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value ?? ""))
            {
                ApplyFilters();
            }
        }
    }

    public ContactRow Selected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public string CountText { get => _countText; private set => Set(ref _countText, value); }

    /// <summary>"Filter: Job title contains "CTO"" while an advanced filter applies.</summary>
    public string AdvancedText => _advanced.IsEmpty ? "" : "Filter: " + _advanced;

    public bool HasAdvancedFilter => !_advanced.IsEmpty;

    /// <summary>Whether "Clear filters" shows: a search, an advanced filter or a quick filter other than All.</summary>
    public bool IsFiltered => !_advanced.IsEmpty || _search.Trim().Length > 0 || _quickFilter != ContactQuickFilter.All;

    public bool IsEmpty => Rows.Count == 0;

    public string EmptyTitle => _all.Count == 0 ? "No contacts yet." : "No contacts match the search and the filters.";

    public string EmptyAction => _all.Count == 0 ? null : "Clear the filters";

    public ICommand NewCommand { get; }

    public ICommand OpenCommand { get; }

    public ICommand EditCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand LogCallCommand { get; }

    public ICommand LogEmailCommand { get; }

    public ICommand FilterCommand { get; }

    public ICommand ClearFiltersCommand { get; }

    public ICommand ExportCommand { get; }

    /// <summary>The fields of the advanced filter.</summary>
    public FilterField[] Fields => _fields ??= CreateFields();

    /// <summary>Selects a quick filter (Navigator.OpenContacts).</summary>
    public void SelectQuickFilter(ContactQuickFilter filter)
    {
        _quickFilter = filter;
        ApplyFilters();
    }

    /// <summary>Reloads the contacts from the store, keeping the search and the filters.</summary>
    public override void Refresh()
    {
        List<ContactRow> rows = null;
        if (Notify.Try(() => rows = ContactService.Rows(), "Loading the contacts"))
        {
            int? selectedId = _selected?.Id;
            _all.Clear();
            foreach (ContactRow row in rows)
            {
                _all.Add(row);
            }

            Selected = selectedId is null ? null : _all.FirstOrDefault(r => r.Id == selectedId);
        }

        ApplyFilters();
    }

    private static FilterField[] CreateFields()
    {
        string[] owners = [];
        Notify.Try(() => owners = LookupService.Users().Select(u => u.Name).ToArray(), "Loading the users");
        return
        [
            new FilterField("FullName", "Name", FilterFieldType.Text),
            new FilterField("Title", "Job title", FilterFieldType.Text),
            new FilterField("Company", "Company", FilterFieldType.Text),
            new FilterField("Email", "Email", FilterFieldType.Text),
            new FilterField("Phone", "Phone", FilterFieldType.Text),
            new FilterField("Stage", "Lifecycle stage", FilterFieldType.Choice, Enum.GetNames<LifecycleStage>()),
            new FilterField("Owner", "Owner", FilterFieldType.Choice, owners),
            new FilterField("LeadSource", "Lead source", FilterFieldType.Choice, LookupService.LeadSources),
            new FilterField("Tags", "Tags", FilterFieldType.Text),
            new FilterField("LastContacted", "Last contacted", FilterFieldType.Date),
            new FilterField("CreatedAt", "Created", FilterFieldType.Date),
        ];
    }

    /// <summary>Applies the search and the advanced filter, counts the quick filters, then shows the quick filter's rows.</summary>
    private void ApplyFilters()
    {
        IEnumerable<ContactRow> matching = _all.Where(r => ContactService.MatchesSearch(r, _search));
        _searched = QueryFilter.Apply(matching, _advanced).ToHashSet();

        Dictionary<ContactQuickFilter, int> counts = ContactService.QuickFilterCounts(_searched);
        for (int i = 0; i < QuickFilterCounts.Count; i++)
        {
            QuickFilterCounts[i] = counts[(ContactQuickFilter)i];
        }

        Rows.Refresh();

        int shown = Rows.Count;
        CountText = shown == _all.Count ? _all.Count + " contacts" : shown + " of " + _all.Count + " contacts";
        OnPropertyChanged(nameof(QuickFilterIndex));
        OnPropertyChanged(nameof(AdvancedText));
        OnPropertyChanged(nameof(HasAdvancedFilter));
        OnPropertyChanged(nameof(IsFiltered));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyAction));
    }

    private void ClearFilters()
    {
        _search = "";
        OnPropertyChanged(nameof(Search));
        _advanced = new FilterQuery();
        _quickFilter = ContactQuickFilter.All;
        ApplyFilters();
    }

    private void Open(ContactRow row)
    {
        if (row is not null)
        {
            Navigator.OpenContact(row.Id);
        }
    }

    private async Task DeleteAsync(ContactRow row)
    {
        if (row is null || !await AppDialogs.ConfirmAsync("Delete contact",
            "Delete " + row.FullName + "? Their activities, tasks and deals are kept without the contact.", "Delete"))
        {
            return;
        }

        if (Notify.Try(() => ContactService.Delete(row.Id), "Deleting the contact"))
        {
            Notify.Success(row.FullName + " deleted.");
            Refresh();
        }
    }
}
