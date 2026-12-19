// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls
{
    // UI Automation of the modern grid columns. The DataGrid's own peers provide the Grid and Table patterns (rows,
    // DataGridCellItemAutomationPeer cells with GridItem/TableItem); the painted cell element below each cell is
    // described by its column: a text, an image, a progress bar (RangeValue) or a group of buttons (Invoke).

    public abstract partial class DataGridViewVisualCell
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new DataGridViewVisualCellAutomationPeer(this);
    }

    public abstract partial class DataGridViewVisualColumn
    {
        /// <summary>The automation control type of the column's cells.</summary>
        internal virtual AutomationControlType CellControlType => AutomationControlType.Text;

        /// <summary>The automation name of a cell (its text by default).</summary>
        internal virtual string CellAutomationName(GridVisualContext c) => c.Text;

        internal virtual string CellAutomationHelpText(GridVisualContext c) => null;

        /// <summary>The read-only range of a cell (RangeValue pattern), or null.</summary>
        internal virtual (double Minimum, double Maximum, double Value)? CellRange(GridVisualContext c) => null;

        /// <summary>The interactive parts of a cell (buttons), in cell coordinates.</summary>
        internal virtual IEnumerable<AutomationPart> CellParts(DataGridViewVisualCell cell, GridVisualContext c) => Array.Empty<AutomationPart>();
    }

    public partial class DataGridViewSubtitleColumn
    {
        internal override string CellAutomationHelpText(GridVisualContext c) => GridVisualData.Text(c.Member(SubtitleMember));
    }

    public partial class DataGridViewAvatarColumn
    {
        internal override AutomationControlType CellControlType => AutomationControlType.Image;

        internal override string CellAutomationName(GridVisualContext c) => NameOf(c);
    }

    public partial class DataGridViewChipColumn
    {
        internal override IEnumerable<AutomationPart> CellParts(DataGridViewVisualCell cell, GridVisualContext c)
        {
            (_, Rect close) = Layout(c);
            if (!close.IsEmpty)
            {
                yield return new AutomationPart("close", AutomationControlType.Button, (string)PartToolTip(c, "close"))
                {
                    Bounds = close,
                    Enabled = c.Enabled,
                    Invoke = () => ActivatePart(cell, "close"),
                };
            }
        }
    }

    public partial class DataGridViewMeterColumn
    {
        internal override AutomationControlType CellControlType => AutomationControlType.ProgressBar;

        internal override string CellAutomationName(GridVisualContext c) => Data(c).Text;

        internal override (double Minimum, double Maximum, double Value)? CellRange(GridVisualContext c)
        {
            (double value, double max, _) = Data(c);
            return (0, max, value);
        }
    }

    public partial class DataGridViewSparklineColumn
    {
        internal override AutomationControlType CellControlType => AutomationControlType.Image;

        internal override string CellAutomationName(GridVisualContext c)
        {
            (double[] values, _, _, string text) = Data(c);
            string summary = values.Length == 0
                ? ControlText.Get("SparklineDefaultNoSamplesText", null)
                : string.Format(CultureInfo.CurrentCulture, "{0}: {1:N0}–{2:N0}", values.Length, values.Min(), values.Max());
            return text.Length > 0 ? text + " (" + summary + ")" : summary;
        }
    }

    public partial class DataGridViewActionsColumn
    {
        internal override AutomationControlType CellControlType => AutomationControlType.Group;

        internal override string CellAutomationName(GridVisualContext c) => Header?.ToString() ?? string.Empty;

        internal override IEnumerable<AutomationPart> CellParts(DataGridViewVisualCell cell, GridVisualContext c)
        {
            if (!IsShown(c))
            {
                yield break;
            }

            foreach ((CardAction action, Rect bounds) in Layout(c))
            {
                object part = (object)action ?? OverflowPart;
                yield return new AutomationPart(part, AutomationControlType.Button, action?.Text ?? "…")
                {
                    AutomationId = action?.Name,
                    Bounds = bounds,
                    Enabled = c.Enabled && (action?.Enabled ?? true),
                    Invoke = () => ActivatePart(cell, part),
                };
            }
        }
    }
}

namespace System.Windows.Automation.Peers
{
    /// <summary>The painted content of a modern grid cell, described by its column.</summary>
    public sealed class DataGridViewVisualCellAutomationPeer : ModernAutomationPeer, IRangeValueProvider
    {
        public DataGridViewVisualCellAutomationPeer(DataGridViewVisualCell owner)
            : base(owner, AutomationControlType.Text)
        {
        }

        private DataGridViewVisualCell Cell => (DataGridViewVisualCell)Owner;

        private DataGridViewVisualColumn Column => Cell.OwningColumn;

        internal override AutomationControlType ControlType => Column?.CellControlType ?? AutomationControlType.Text;

        internal override string DefaultName => Column?.CellAutomationName(Cell.Context()) ?? Cell.FormattedValue;

        internal override string DefaultHelpText => Column?.CellAutomationHelpText(Cell.Context());

        internal override object GetOwnPattern(PatternInterface patternInterface)
            => patternInterface == PatternInterface.RangeValue && Column?.CellRange(Cell.Context()) is not null ? this : null;

        internal override IEnumerable<AutomationPart> GetParts() => Column?.CellParts(Cell, Cell.Context()) ?? Array.Empty<AutomationPart>();

        private (double Minimum, double Maximum, double Value) Range => Column?.CellRange(Cell.Context()) ?? (0, 0, 0);

        public double Value => Range.Value;

        public bool IsReadOnly => true;

        public double Maximum => Range.Maximum;

        public double Minimum => Range.Minimum;

        public double LargeChange => 0;

        public double SmallChange => 0;

        public void SetValue(double value) => throw new InvalidOperationException("The value is read-only.");
    }
}
