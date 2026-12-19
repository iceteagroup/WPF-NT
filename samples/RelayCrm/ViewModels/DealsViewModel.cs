// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Input;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>A stage of the deals board: its column (the stage id as the card status), caption and tone.</summary>
public sealed record BoardStage(StageItem Stage, string Value, string Text, System.Windows.Controls.MeterTone Tone);

/// <summary>
/// The deals pipeline (the Wisej DealsView): a board with one column per stage (drag a card to change its stage; Lost
/// asks why), or a list, filtered by owner, close date and amount; the dashboard and the reports open it filtered
/// (<see cref="ShowList"/>).
/// </summary>
public sealed class DealsViewModel : PageViewModel
{
    private List<StageItem> _stages = new();
    private IReadOnlyList<DealRow> _rows = [];
    private DealFilter _drillDown;
    private bool _loading;
    private bool _isList;
    private int _ownerId;
    private DateTime? _closeFrom, _closeTo;
    private string _amountMin = "", _amountMax = "";
    private DealRow _selected;
    private string _summary = "0 deals", _caption = "";
    private IReadOnlyList<BoardStage> _columns = [];

    public DealsViewModel()
    {
        _loading = true;
        try
        {
            Notify.Try(LoadLookups, "Loading the stages");
            _ownerId = DealService.DefaultFilter().OwnerId ?? 0;
        }
        finally
        {
            _loading = false;
        }

        NewCommand = new AsyncCommand(async () =>
        {
            if (await AppDialogs.EditDealAsync(null))
            {
                Refresh();
            }
        });
        BoardCommand = new RelayCommand(() => IsList = false);
        ListCommand = new RelayCommand(() => IsList = true);
        RefreshCommand = new RelayCommand(Refresh);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        OpenCommand = new AsyncCommand(p => OpenAsync(p as DealRow ?? Selected));
        EditCommand = new AsyncCommand(async p =>
        {
            if ((p as DealRow ?? Selected) is { } deal && await AppDialogs.EditDealAsync(deal.Id))
            {
                Refresh();
            }
        });
        DeleteCommand = new AsyncCommand(p => DeleteAsync(p as DealRow ?? Selected));
        MoveToCommand = new AsyncCommand(async p =>
        {
            if (Selected is { } deal && p is StageItem stage && stage.Id != deal.StageId)
            {
                await MoveDealAsync(deal, stage, null);
            }
        });
    }

    /// <summary>"Move to stage" of the context menu (parameter: the <see cref="StageItem"/>; the deal: <see cref="Selected"/>).</summary>
    public ICommand MoveToCommand { get; }

    public override Page Page => Page.Deals;

    /// <summary>The stages, in order (board columns, the "Move to stage" menu).</summary>
    public IReadOnlyList<StageItem> Stages => _stages;

    /// <summary>The board's columns: "Discovery · $652K · 25%".</summary>
    public IReadOnlyList<BoardStage> Columns { get => _columns; private set => Set(ref _columns, value); }

    /// <summary>The deals matching the filters (the board's cards and the list's rows).</summary>
    public IReadOnlyList<DealRow> Rows { get => _rows; private set => Set(ref _rows, value); }

    /// <summary>The list instead of the board.</summary>
    public bool IsList { get => _isList; set => Set(ref _isList, value); }

    /// <summary>"All owners" and the users (the owner filter).</summary>
    public IReadOnlyList<ListItem> Owners { get; private set; } = [];

    public int OwnerId
    {
        get => _ownerId;
        set
        {
            if (Set(ref _ownerId, value))
            {
                Refresh();
            }
        }
    }

    public DateTime? CloseFrom
    {
        get => _closeFrom;
        set
        {
            if (Set(ref _closeFrom, value?.Date))
            {
                Refresh();
            }
        }
    }

    public DateTime? CloseTo
    {
        get => _closeTo;
        set
        {
            if (Set(ref _closeTo, value?.Date))
            {
                Refresh();
            }
        }
    }

    /// <summary>The minimum amount as typed ("25,000"; checked when the box is left).</summary>
    public string AmountMin
    {
        get => _amountMin;
        set => SetAmount(ref _amountMin, value, nameof(AmountMin));
    }

    public string AmountMax
    {
        get => _amountMax;
        set => SetAmount(ref _amountMax, value, nameof(AmountMax));
    }

    public DealRow Selected { get => _selected; set => Set(ref _selected, value); }

    /// <summary>"80 deals · $4.7M total · $2.3M open".</summary>
    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    /// <summary>The drill-down caption ("Won in October 2026  (3 deals)"), empty without one.</summary>
    public string Caption { get => _caption; private set => Set(ref _caption, value); }

    public bool IsEmpty => _rows.Count == 0;

    public ICommand NewCommand { get; }

    public ICommand BoardCommand { get; }

    public ICommand ListCommand { get; }

    public ICommand RefreshCommand { get; }

    public ICommand ClearFiltersCommand { get; }

    public ICommand OpenCommand { get; }

    public ICommand EditCommand { get; }

    public ICommand DeleteCommand { get; }

    /// <summary>Switches to the list and applies <paramref name="filter"/> (dashboard and report drill-downs).</summary>
    public void ShowList(DealFilter filter)
    {
        filter ??= new DealFilter();
        _loading = true;
        try
        {
            OwnerId = filter.OwnerId ?? 0;
            CloseFrom = filter.CloseFrom;
            CloseTo = filter.CloseTo;
            AmountMin = FormatAmount(filter.AmountMin);
            AmountMax = FormatAmount(filter.AmountMax);
            _drillDown = filter;
            IsList = true;
        }
        finally
        {
            _loading = false;
        }

        Refresh();
    }

    /// <summary>Reloads the deals.</summary>
    public override void Refresh()
    {
        if (_loading)
        {
            return;
        }

        DealFilter filter = CurrentFilter();
        List<DealRow> list = null;
        if (!Notify.Try(() => list = DealService.Deals(filter), "Loading the deals"))
        {
            return;
        }

        int? selectedId = _selected?.Id;
        Rows = list;
        Selected = selectedId is null ? null : list.FirstOrDefault(r => r.Id == selectedId);
        Columns = _stages.Select(s =>
        {
            List<DealRow> deals = list.Where(r => r.StageId == s.Id).ToList();
            string text = s.Name + " · " + Fmt.MoneyShort(deals.Sum(d => d.Amount)) + (s.IsWon || s.IsLost ? "" : " · " + s.Probability + "%");
            return new BoardStage(s, StatusOf(s), text, Tones.DealStageTone(s.IsWon, s.IsLost).ToMeter());
        }).ToList();

        Caption = string.IsNullOrEmpty(filter.Caption) ? "" : filter.Caption + "  (" + (list.Count == 1 ? "1 deal" : list.Count + " deals") + ")";
        decimal open = list.Where(r => r.IsOpen).Sum(r => r.Amount);
        Summary = list.Count + (list.Count == 1 ? " deal" : " deals") + " · " + Fmt.MoneyShort(list.Sum(r => r.Amount)) + " total · " + Fmt.MoneyShort(open) + " open";
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>The stage of a board column value (the stage id as text, a card's DealRow.Status).</summary>
    public StageItem StageOf(string value) => _stages.FirstOrDefault(s => StatusOf(s) == value);

    public static string StatusOf(StageItem stage) => stage.Id.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Moves a deal to a stage, before another card or at the end of the column; moving to a lost stage asks why (a
    /// cancelled question cancels the move). Completes with true when the deal moved.
    /// </summary>
    public async Task<bool> MoveDealAsync(DealRow row, StageItem stage, DealRow before, string reason = null)
    {
        bool stageChanged = row.StageId != stage.Id;
        if (stageChanged && stage.IsLost && reason is null)
        {
            reason = await AppDialogs.AskLostReasonAsync(row.Title);
            if (reason is null)
            {
                Refresh();
                return false;
            }
        }

        if (!Notify.Try(() => DealService.MoveToStage(row.Id, stage.Id, -1, reason, before?.Id), "Moving the deal"))
        {
            Refresh();
            return false;
        }

        if (stageChanged)
        {
            if (stage.IsWon)
            {
                Notify.Success("Deal won: " + row.Title + " · " + row.AmountText);
            }
            else if (stage.IsLost)
            {
                Notify.Info("Deal marked as lost: " + row.Title);
            }
            else
            {
                Notify.Success(row.Title + " moved to " + stage.Name + ".");
            }
        }

        Refresh();
        return true;
    }

    /// <summary>A card was dropped (the board wrote its new status and BoardOrder): saves the move.</summary>
    public Task<bool> CardMovedAsync(DealRow row, string columnValue)
    {
        StageItem stage = StageOf(columnValue);
        if (stage is null)
        {
            return Task.FromResult(false);
        }

        // The card the moved one is placed before (the board rewrote BoardOrder), or the end of the column.
        DealRow before = _rows.Where(r => r != row && r.Status == columnValue && r.BoardOrder > row.BoardOrder)
            .OrderBy(r => r.BoardOrder).FirstOrDefault();
        return MoveDealAsync(row, stage, before);
    }

    private void LoadLookups()
    {
        _stages = LookupService.Stages();
        var owners = LookupService.Users().Select(u => new ListItem(u.Id, u.Name)).ToList();
        owners.Insert(0, new ListItem(0, "All owners"));
        Owners = owners;
    }

    private DealFilter CurrentFilter() => new()
    {
        OwnerId = _ownerId != 0 ? _ownerId : null,
        CloseFrom = _closeFrom,
        CloseTo = _closeTo,
        AmountMin = ParseAmount(_amountMin),
        AmountMax = ParseAmount(_amountMax),
        Search = _drillDown?.Search,
        StageId = _drillDown?.StageId,
        OpenOnly = _drillDown?.OpenOnly ?? false,
        WonOnly = _drillDown?.WonOnly ?? false,
        Caption = _drillDown?.Caption,
    };

    private void SetAmount(ref string field, string value, string name)
    {
        value = (value ?? "").Trim();
        if (value.Length > 0 && ParseAmount(value) is null)
        {
            Notify.Warning("Enter an amount like 25,000.");
            value = "";
        }

        field = value;
        OnPropertyChanged(name);
        Refresh();
    }

    private static string FormatAmount(decimal? value) => value is null ? "" : value.Value.ToString("N0", Fmt.Culture);

    private static decimal? ParseAmount(string text) =>
        decimal.TryParse((text ?? "").Trim().TrimStart('$'), NumberStyles.Number, Fmt.Culture, out decimal value) ? value : null;

    private void ClearFilters()
    {
        _loading = true;
        try
        {
            OwnerId = 0;
            CloseFrom = null;
            CloseTo = null;
            AmountMin = "";
            AmountMax = "";
            _drillDown = null;
        }
        finally
        {
            _loading = false;
        }

        Refresh();
    }

    private async Task OpenAsync(DealRow deal)
    {
        if (deal is not null && await Navigator.OpenDealAsync(deal.Id))
        {
            Refresh();
        }
    }

    private async Task DeleteAsync(DealRow deal)
    {
        if (deal is null || !await AppDialogs.ConfirmAsync("Delete deal", "Delete \"" + deal.Title + "\"? Its activities and tasks are kept.", "Delete"))
        {
            return;
        }

        if (Notify.Try(() => DealService.Delete(deal.Id), "Deleting the deal"))
        {
            Notify.Success("Deal deleted.");
            Refresh();
        }
    }
}
