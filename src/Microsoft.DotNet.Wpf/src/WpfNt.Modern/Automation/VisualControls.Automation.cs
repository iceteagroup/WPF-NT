// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls
{
    // The UI Automation peers of the Visual group (System.Windows.Automation.Peers below).

    public partial class Avatar
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new AvatarAutomationPeer(this);
    }

    public partial class AvatarGroup
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new ModernAutomationPeer(this, AutomationControlType.List);
    }

    public partial class ChipLabel
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new ChipLabelAutomationPeer(this);
    }

    public partial class SegmentedButton
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new SegmentedButtonAutomationPeer(this);

        /// <summary>The segment shown by an option element (a SegmentOption or a ChipGroup chip), or null.</summary>
        internal Segment SegmentOf(FrameworkElement option) => Items.FirstOrDefault(s => ReferenceEquals(GetOptionControl(s), option));

        /// <summary>The option elements in item order.</summary>
        internal IEnumerable<FrameworkElement> OptionControls => Items.Select(GetOptionControl).Where(c => c is not null);
    }

    internal sealed partial class SegmentOption
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new SegmentItemAutomationPeer(this, _owner, () => Segment);
    }

    public partial class MeterBar
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new RangeAutomationPeer(this, () => (0, Maximum, Value), () => Label, () => ValueText);
    }

    public partial class RadialGauge
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new RangeAutomationPeer(this, () => (Minimum, Maximum, Value), () => Label, () => null);
    }

    public partial class Sparkline
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new ModernAutomationPeer(this, AutomationControlType.Image);
    }

    public partial class KpiPanel
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new KpiPanelAutomationPeer(this);

        internal void PerformActivate() => Activate();
    }

    public partial class HeatmapCalendar
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new HeatmapCalendarAutomationPeer(this);

        internal int DayCount => values.Length;

        internal DateTime FirstDay => startDate;

        internal int WeekOffset => Offset;

        internal void PerformCellClick(int index) => RaiseCellClick(index);
    }

    public partial class ChartView
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new ModernAutomationPeer(this, AutomationControlType.Image);
    }

    public partial class EmptyState
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new EmptyStateAutomationPeer(this);
    }
}

namespace System.Windows.Automation.Peers
{
    /// <summary>
    /// An <see cref="Avatar"/>: an image named by its label (and presence); a portrait of an
    /// <see cref="AvatarGroup"/> is a list item that can be invoked (the "+N" overflow portrait is a button).
    /// </summary>
    public sealed class AvatarAutomationPeer : ModernAutomationPeer, IInvokeProvider
    {
        public AvatarAutomationPeer(Avatar owner)
            : base(owner, AutomationControlType.Image)
        {
        }

        private Avatar Avatar => (Avatar)Owner;

        private bool InGroup => FindAncestor<AvatarGroup>(Avatar) is not null;

        internal override AutomationControlType ControlType
            => !InGroup ? AutomationControlType.Image : Avatar.InitialsOverride is { Length: > 0 } ? AutomationControlType.Button : AutomationControlType.ListItem;

        internal override string DefaultName => Avatar.InitialsOverride ?? Avatar.Text;

        internal override string DefaultHelpText => Avatar.SubLabel;

        internal override string DefaultItemStatus => Avatar.PresenceText;

        internal override object GetOwnPattern(PatternInterface patternInterface)
            => patternInterface == PatternInterface.Invoke && InGroup ? this : null;

        void IInvokeProvider.Invoke()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }

            Avatar.PerformClick();
        }

        internal static T FindAncestor<T>(DependencyObject element) where T : DependencyObject
        {
            for (DependencyObject d = element is Visual ? VisualTreeHelper.GetParent(element) : null; d is not null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            {
                if (d is T match)
                {
                    return match;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// A <see cref="ChipLabel"/>: text, or a toggle button when it is selectable; a chip of a <see cref="ChipGroup"/>
    /// is a list item (SelectionItem). A closable chip has a "close" button part.
    /// </summary>
    public sealed class ChipLabelAutomationPeer : ModernAutomationPeer, IToggleProvider, IInvokeProvider
    {
        public ChipLabelAutomationPeer(ChipLabel owner)
            : base(owner, AutomationControlType.Text)
        {
        }

        private ChipLabel Chip => (ChipLabel)Owner;

        private ChipGroup Group => AvatarAutomationPeer.FindAncestor<ChipGroup>(Chip);

        internal override AutomationControlType ControlType
            => Group is not null ? AutomationControlType.ListItem : Chip.Selectable ? AutomationControlType.Button : AutomationControlType.Text;

        internal override string DefaultName => Chip.Text;

        internal override object GetOwnPattern(PatternInterface patternInterface)
        {
            if (Group is { } group)
            {
                return patternInterface is PatternInterface.SelectionItem or PatternInterface.Invoke
                    ? new SegmentItemAutomationPeer.SelectionItem(this, group, () => group.SegmentOf(Chip))
                    : null;
            }

            return patternInterface switch
            {
                PatternInterface.Toggle when Chip.Selectable => this,
                PatternInterface.Invoke when !Chip.Selectable && Chip.Command is not null => this,
                _ => null,
            };
        }

        internal override IEnumerable<AutomationPart> GetParts()
        {
            if (!Chip.Closable)
            {
                yield break;
            }

            ChipLabel chip = Chip;
            ChipGroup group = Group;
            yield return new AutomationPart("close", AutomationControlType.Button, VisualPaint.Format(ControlText.Get("ChipLabelDefaultCloseText", chip.CloseText), chip.Text))
            {
                Bounds = chip.CloseBounds,
                Enabled = chip.IsEnabled,
                Invoke = group is not null && group.SegmentOf(chip) is { } segment ? () => group.ProcessChipClose(segment) : chip.PerformClose,
            };
        }

        ToggleState IToggleProvider.ToggleState => Chip.Selected ? ToggleState.On : ToggleState.Off;

        void IToggleProvider.Toggle()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }

            Chip.PerformClick();
        }

        void IInvokeProvider.Invoke()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }

            Chip.PerformClick();
        }
    }

    /// <summary>
    /// A <see cref="SegmentedButton"/> (or <see cref="ChipGroup"/>): a list whose options are its selectable items
    /// (one or multiple selection).
    /// </summary>
    public sealed class SegmentedButtonAutomationPeer : ModernAutomationPeer
    {
        public SegmentedButtonAutomationPeer(SegmentedButton owner)
            : base(owner, AutomationControlType.List)
        {
        }

        private SegmentedButton Segments => (SegmentedButton)Owner;

        internal override (bool Multiple, bool Required)? Selection
            => (Segments.SelectionMode == SegmentSelectionMode.Multiple, !Segments.AllowDeselect && Segments.SelectedIndex >= 0);

        internal override object GetOwnPattern(PatternInterface patternInterface)
            => patternInterface == PatternInterface.Selection ? new SelectionOverElements(this) : null;

        private sealed class SelectionOverElements : ISelectionProvider
        {
            private readonly SegmentedButtonAutomationPeer _peer;

            internal SelectionOverElements(SegmentedButtonAutomationPeer peer) => _peer = peer;

            public bool CanSelectMultiple => _peer.Selection?.Multiple == true;

            public bool IsSelectionRequired => _peer.Selection?.Required == true;

            public IRawElementProviderSimple[] GetSelection()
            {
                SegmentedButton owner = _peer.Segments;
                return owner.SelectedItems
                    .Select(owner.GetOptionControl)
                    .Where(c => c is not null)
                    .Select(c => _peer.ProviderFromPeer(CreatePeerForElement(c)))
                    .ToArray();
            }
        }
    }

    /// <summary>One option of a <see cref="SegmentedButton"/>: a list item that can be selected and invoked.</summary>
    public sealed class SegmentItemAutomationPeer : ModernAutomationPeer
    {
        private readonly SegmentedButton _owner;
        private readonly Func<Segment> _segment;

        internal SegmentItemAutomationPeer(FrameworkElement option, SegmentedButton owner, Func<Segment> segment)
            : base(option, AutomationControlType.ListItem)
        {
            _owner = owner;
            _segment = segment;
        }

        internal override string DefaultName => _segment()?.Text;

        internal override object GetOwnPattern(PatternInterface patternInterface)
            => patternInterface is PatternInterface.SelectionItem or PatternInterface.Invoke ? new SelectionItem(this, _owner, _segment) : null;

        /// <summary>SelectionItem and Invoke over a segment of a segmented button.</summary>
        internal sealed class SelectionItem : ISelectionItemProvider, IInvokeProvider
        {
            private readonly ModernAutomationPeer _peer;
            private readonly SegmentedButton _owner;
            private readonly Func<Segment> _segment;

            internal SelectionItem(ModernAutomationPeer peer, SegmentedButton owner, Func<Segment> segment)
            {
                _peer = peer;
                _owner = owner;
                _segment = segment;
            }

            private int Index
            {
                get
                {
                    if (!_peer.IsEnabled())
                    {
                        throw new ElementNotEnabledException();
                    }

                    int index = _segment() is { } s ? _owner.Items.IndexOf(s) : -1;
                    return index >= 0 ? index : throw new ElementNotAvailableException();
                }
            }

            public bool IsSelected => _segment() is { } s && _owner.IsSelected(s);

            public IRawElementProviderSimple SelectionContainer => _peer.Provider(CreatePeerForElement(_owner));

            public void Select() => _owner.SelectedIndex = Index;

            public void AddToSelection()
            {
                int index = Index;
                if (_owner.SelectionMode == SegmentSelectionMode.One && _owner.SelectedIndex >= 0 && _owner.SelectedIndex != index)
                {
                    throw new InvalidOperationException("The control allows one selected item.");
                }

                _owner.SetSelected(index, true);
            }

            public void RemoveFromSelection() => _owner.SetSelected(Index, false);

            public void Invoke() => _owner.ProcessItemClick(_owner.Items[Index]);
        }
    }

    /// <summary>A meter or gauge (<see cref="MeterBar"/>, <see cref="RadialGauge"/>): a progress bar with a read-only range value.</summary>
    public sealed class RangeAutomationPeer : ModernAutomationPeer, IRangeValueProvider
    {
        private readonly Func<(double Minimum, double Maximum, double Value)> _range;
        private readonly Func<string> _label;
        private readonly Func<string> _valueText;

        internal RangeAutomationPeer(FrameworkElement owner, Func<(double, double, double)> range, Func<string> label, Func<string> valueText)
            : base(owner, AutomationControlType.ProgressBar)
        {
            _range = range;
            _label = label;
            _valueText = valueText;
        }

        internal override string DefaultName => _label();

        internal override string DefaultItemStatus => _valueText();

        internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.RangeValue ? this : null;

        public double Value => _range().Value;

        public bool IsReadOnly => true;

        public double Maximum => _range().Maximum;

        public double Minimum => _range().Minimum;

        public double LargeChange => 0;

        public double SmallChange => 0;

        public void SetValue(double value) => throw new InvalidOperationException("The value is read-only.");
    }

    /// <summary>
    /// A <see cref="KpiPanel"/>: a group (a button when it is clickable) with the metric as a read-only value (and the
    /// progress of a progress bar or gauge visual as a range value); an icon that raises IconClick is a button part.
    /// </summary>
    public sealed class KpiPanelAutomationPeer : ModernAutomationPeer, IInvokeProvider, IValueProvider, IRangeValueProvider
    {
        public KpiPanelAutomationPeer(KpiPanel owner)
            : base(owner, AutomationControlType.Group)
        {
        }

        private KpiPanel Kpi => (KpiPanel)Owner;

        private bool HasProgress => Kpi.Visual is KpiVisual.ProgressBar or KpiVisual.Gauge;

        internal override AutomationControlType ControlType => Kpi.Clickable ? AutomationControlType.Button : AutomationControlType.Group;

        internal override string DefaultName => Kpi.Title;

        internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface switch
        {
            PatternInterface.Invoke when Kpi.Clickable => this,
            PatternInterface.Value => this,
            PatternInterface.RangeValue when HasProgress => this,
            _ => null,
        };

        internal override IEnumerable<AutomationPart> GetParts()
        {
            KpiPanel kpi = Kpi;
            if (kpi.Icon.Length > 0 && !kpi.IconBounds.IsEmpty)
            {
                yield return new AutomationPart("icon", AutomationControlType.Button, kpi.Title)
                {
                    Bounds = kpi.IconBounds,
                    Enabled = kpi.IsEnabled,
                    Invoke = kpi.PerformIconClick,
                };
            }
        }

        void IInvokeProvider.Invoke()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }

            Kpi.PerformActivate();
        }

        string IValueProvider.Value => Kpi.Value;

        bool IValueProvider.IsReadOnly => true;

        void IValueProvider.SetValue(string value) => throw new InvalidOperationException("The value is read-only.");

        double IRangeValueProvider.Value => Kpi.ProgressValue;

        bool IRangeValueProvider.IsReadOnly => true;

        double IRangeValueProvider.Maximum => Kpi.Maximum;

        double IRangeValueProvider.Minimum => 0;

        double IRangeValueProvider.LargeChange => 0;

        double IRangeValueProvider.SmallChange => 0;

        void IRangeValueProvider.SetValue(double value) => throw new InvalidOperationException("The value is read-only.");
    }

    /// <summary>
    /// A <see cref="HeatmapCalendar"/>: a calendar with the Grid pattern (7 weekday rows by week columns); every day is
    /// a data item (GridItem, Invoke raises CellClick) named by its date and value.
    /// </summary>
    public sealed class HeatmapCalendarAutomationPeer : ModernAutomationPeer, IGridProvider
    {
        public HeatmapCalendarAutomationPeer(HeatmapCalendar owner)
            : base(owner, AutomationControlType.Calendar)
        {
        }

        private HeatmapCalendar Calendar => (HeatmapCalendar)Owner;

        internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Grid ? this : null;

        internal override IEnumerable<AutomationPart> GetParts()
        {
            HeatmapCalendar calendar = Calendar;
            for (int i = 0; i < calendar.DayCount; i++)
            {
                yield return Day(calendar, i);
            }
        }

        private AutomationPart Day(HeatmapCalendar calendar, int index)
        {
            int position = index + calendar.WeekOffset;
            int day = index;
            return new AutomationPart(calendar.FirstDay.AddDays(index), AutomationControlType.DataItem, calendar.CellToolTip(index))
            {
                Bounds = calendar.CellBounds(index),
                Enabled = calendar.IsEnabled,
                Cell = (position % 7, position / 7),
                GridContainer = this,
                Invoke = () => calendar.PerformCellClick(day),
            };
        }

        int IGridProvider.RowCount => 7;

        int IGridProvider.ColumnCount => Calendar.GetGeometry().Columns;

        IRawElementProviderSimple IGridProvider.GetItem(int row, int column)
        {
            if (row is < 0 or >= 7 || column < 0 || column >= Calendar.GetGeometry().Columns)
            {
                throw new ArgumentOutOfRangeException(row < 0 || row >= 7 ? nameof(row) : nameof(column));
            }

            int index = (column * 7) + row - Calendar.WeekOffset;
            if (index < 0 || index >= Calendar.DayCount)
            {
                return null;
            }

            return FindPart(Calendar.FirstDay.AddDays(index)) is { } peer ? ProviderFromPeer(peer) : null;
        }
    }

    /// <summary>An <see cref="EmptyState"/>: a group named by its title; its action buttons are real buttons (children).</summary>
    public sealed class EmptyStateAutomationPeer : ModernAutomationPeer
    {
        public EmptyStateAutomationPeer(EmptyState owner)
            : base(owner, AutomationControlType.Group)
        {
        }

        internal override string DefaultName => ((EmptyState)Owner).Title;

        internal override string DefaultHelpText => ((EmptyState)Owner).Description;
    }
}
