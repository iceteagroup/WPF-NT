// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>
/// The companies list (the Wisej CompaniesView): search, quick filters with counts, the advanced filter, CSV export and
/// paging (50 per page); a header click sorts every matching company, not only the page.
/// </summary>
public sealed class CompaniesViewModel : PageViewModel
{
    public const int PageSize = 50;

    private List<CompanyRow> _rows = new();
    private List<CompanyRow> _filtered = new();
    private int _pageIndex;
    private CompanyQuickFilter _quickFilter;
    private FilterQuery _advanced = new();
    private FilterField[] _fields;
    private string _search = "";
    private CompanyRow _selected;
    private string _countText = "0 companies", _pageText = "0 of 0";
    private string _sortProperty;
    private ListSortDirection _sortDirection;

    public CompaniesViewModel()
    {
        QuickFilters = ["All", "My companies", "With open deals", "Customers"];
        QuickFilterCounts = new ObservableCollection<int>(new int[QuickFilters.Count]);
        _quickFilter = CompanyService.DefaultQuickFilter;

        NewCommand = new AsyncCommand(async () =>
        {
            if (await AppDialogs.EditCompanyAsync(null))
            {
                Refresh();
            }
        });
        OpenCommand = new RelayCommand(p =>
        {
            if ((p as CompanyRow ?? Selected) is { } row)
            {
                Navigator.OpenCompany(row.Id);
            }
        });
        EditCommand = new AsyncCommand(async p =>
        {
            if ((p as CompanyRow ?? Selected) is { } row && await AppDialogs.EditCompanyAsync(row.Id))
            {
                Refresh();
            }
        }, _ => Selected is not null);
        DeleteCommand = new AsyncCommand(p => DeleteAsync(p as CompanyRow ?? Selected), _ => Selected is not null);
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
        PreviousCommand = new RelayCommand(() =>
        {
            _pageIndex--;
            ShowPage();
        }, () => _pageIndex > 0);
        NextCommand = new RelayCommand(() =>
        {
            _pageIndex++;
            ShowPage();
        }, () => _pageIndex < PageCount - 1);
        ExportCommand = new AsyncCommand(() => CsvExport.SaveAsync(_filtered, "companies.csv",
            new CsvColumn<CompanyRow>("Company", r => r.Name), new CsvColumn<CompanyRow>("Industry", r => r.Industry),
            new CsvColumn<CompanyRow>("Country", r => r.Country), new CsvColumn<CompanyRow>("City", r => r.City),
            new CsvColumn<CompanyRow>("Owner", r => r.OwnerName), new CsvColumn<CompanyRow>("Contacts", r => r.Contacts),
            new CsvColumn<CompanyRow>("Open deals", r => r.OpenValue), new CsvColumn<CompanyRow>("Won revenue", r => r.WonRevenue),
            new CsvColumn<CompanyRow>("Won, 12 months", r => r.WonTrend), new CsvColumn<CompanyRow>("Tags", r => r.Tags)));
    }

    public override Page Page => Page.Companies;

    /// <summary>The companies of the current page.</summary>
    public ObservableCollection<CompanyRow> Rows { get; } = new();

    public IReadOnlyList<string> QuickFilters { get; }

    public ObservableCollection<int> QuickFilterCounts { get; }

    public int QuickFilterIndex
    {
        get => (int)_quickFilter;
        set
        {
            if (value >= 0 && value != (int)_quickFilter)
            {
                _quickFilter = (CompanyQuickFilter)value;
                ApplyFilters();
            }
        }
    }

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

    public CompanyRow Selected { get => _selected; set => Set(ref _selected, value); }

    public string CountText { get => _countText; private set => Set(ref _countText, value); }

    /// <summary>"1–50 of 120    Page 1 of 3".</summary>
    public string PageText { get => _pageText; private set => Set(ref _pageText, value); }

    public string AdvancedText => _advanced.IsEmpty ? "" : "Filter: " + _advanced;

    public bool HasAdvancedFilter => !_advanced.IsEmpty;

    public bool IsFiltered => !_advanced.IsEmpty || _search.Trim().Length > 0 || _quickFilter != CompanyQuickFilter.All;

    public bool IsEmpty => _filtered.Count == 0;

    public string EmptyTitle => _rows.Count == 0 ? "No companies yet." : "No companies match the search and the filters.";

    public string EmptyAction => _rows.Count == 0 ? null : "Clear the filters";

    /// <summary>The property the list is sorted by, and the direction (the view shows the glyph).</summary>
    public string SortProperty => _sortProperty;

    public ListSortDirection SortDirection => _sortDirection;

    public int PageCount => Math.Max(1, (_filtered.Count + PageSize - 1) / PageSize);

    public ICommand NewCommand { get; }

    public ICommand OpenCommand { get; }

    public ICommand EditCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand FilterCommand { get; }

    public ICommand ClearFiltersCommand { get; }

    public ICommand PreviousCommand { get; }

    public ICommand NextCommand { get; }

    public ICommand ExportCommand { get; }

    public FilterField[] Fields => _fields ??= CreateFields();

    public override void Refresh()
    {
        Notify.Try(() => _rows = CompanyService.List(), "Loading the companies");
        ApplyFilters(keepPage: true);
    }

    /// <summary>Sorts every matching company by a property (a header click: ascending, then descending).</summary>
    public void SortBy(string property)
    {
        if (string.IsNullOrEmpty(property))
        {
            return;
        }

        _sortDirection = _sortProperty == property && _sortDirection == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        _sortProperty = property;
        SortFiltered();
        ShowPage();
    }

    private static FilterField[] CreateFields()
    {
        string[] owners = [];
        Notify.Try(() => owners = LookupService.Users().Select(u => u.Name).ToArray(), "Loading the users");
        return
        [
            new FilterField("Name", "Name", FilterFieldType.Text),
            new FilterField("Industry", "Industry", FilterFieldType.Choice, LookupService.Industries),
            new FilterField("Size", "Size", FilterFieldType.Choice, LookupService.CompanySizes),
            new FilterField("Country", "Country", FilterFieldType.Text),
            new FilterField("City", "City", FilterFieldType.Text),
            new FilterField("OwnerName", "Owner", FilterFieldType.Choice, owners),
            new FilterField("Contacts", "Contacts", FilterFieldType.Number),
            new FilterField("OpenDeals", "Open deals", FilterFieldType.Number),
            new FilterField("OpenValue", "Open deal value", FilterFieldType.Number),
            new FilterField("WonRevenue", "Won revenue", FilterFieldType.Number),
            new FilterField("AnnualRevenue", "Annual revenue", FilterFieldType.Number),
            new FilterField("Tags", "Tags", FilterFieldType.Text),
            new FilterField("CreatedAt", "Created", FilterFieldType.Date),
        ];
    }

    private void ApplyFilters(bool keepPage = false)
    {
        string search = _search.Trim();
        IEnumerable<CompanyRow> query = _rows;
        if (search.Length > 0)
        {
            query = query.Where(r => Text.Has(r.Name, search) || Text.Has(r.Industry, search) || Text.Has(r.City, search)
                || Text.Has(r.Country, search) || Text.Has(r.OwnerName, search) || Text.Has(r.Tags, search));
        }

        List<CompanyRow> searched = QueryFilter.Apply(query, _advanced).ToList();
        for (int i = 0; i < QuickFilterCounts.Count; i++)
        {
            QuickFilterCounts[i] = CompanyService.Apply(searched, (CompanyQuickFilter)i, CurrentUser.Id).Count();
        }

        _filtered = CompanyService.Apply(searched, _quickFilter, CurrentUser.Id).ToList();
        SortFiltered();

        int total = _rows.Count;
        CountText = _filtered.Count == total ? total + (total == 1 ? " company" : " companies") : _filtered.Count + " of " + total + " companies";
        if (!keepPage)
        {
            _pageIndex = 0;
        }

        OnPropertyChanged(nameof(QuickFilterIndex));
        OnPropertyChanged(nameof(AdvancedText));
        OnPropertyChanged(nameof(HasAdvancedFilter));
        OnPropertyChanged(nameof(IsFiltered));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyAction));
        ShowPage();
    }

    private void SortFiltered()
    {
        if (_sortProperty is null)
        {
            return;
        }

        PropertyDescriptor property = TypeDescriptor.GetProperties(typeof(CompanyRow))[_sortProperty];
        if (property is null)
        {
            return;
        }

        Func<CompanyRow, object> key = r => property.GetValue(r);
        IComparer<object> comparer = Comparer<object>.Create((a, b) => a is double[] || b is double[] ? 0 : Comparer<object>.Default.Compare(a, b));
        _filtered = (_sortDirection == ListSortDirection.Ascending ? _filtered.OrderBy(key, comparer) : _filtered.OrderByDescending(key, comparer)).ToList();
    }

    private void ShowPage()
    {
        _pageIndex = Math.Min(_pageIndex, PageCount - 1);
        int? selectedId = _selected?.Id;
        List<CompanyRow> page = _filtered.Skip(_pageIndex * PageSize).Take(PageSize).ToList();
        Rows.Clear();
        foreach (CompanyRow row in page)
        {
            Rows.Add(row);
        }

        Selected = selectedId is null ? null : Rows.FirstOrDefault(r => r.Id == selectedId);
        int first = _filtered.Count == 0 ? 0 : (_pageIndex * PageSize) + 1;
        PageText = first + "–" + ((_pageIndex * PageSize) + page.Count) + " of " + _filtered.Count + "    Page " + (_pageIndex + 1) + " of " + PageCount;
        OnPropertyChanged(nameof(SortProperty));
        CommandManager.InvalidateRequerySuggested();
    }

    private void ClearFilters()
    {
        _search = "";
        OnPropertyChanged(nameof(Search));
        _advanced = new FilterQuery();
        _quickFilter = CompanyQuickFilter.All;
        ApplyFilters();
    }

    private async Task DeleteAsync(CompanyRow row)
    {
        if (row is null || !await AppDialogs.ConfirmAsync("Delete company",
            "Delete " + row.Name + "? Its contacts, deals, activities and tasks are kept but no longer linked to a company.", "Delete"))
        {
            return;
        }

        if (Notify.Try(() => CompanyService.Delete(row.Id), "Deleting the company"))
        {
            Notify.Success(row.Name + " deleted.");
            Refresh();
        }
    }
}
