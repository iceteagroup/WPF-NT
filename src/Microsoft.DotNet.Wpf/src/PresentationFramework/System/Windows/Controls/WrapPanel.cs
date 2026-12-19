// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

//
// Description: Contains the WrapPanel class.
//              Spec at WrapPanel.xml
//

using MS.Internal;
using MS.Internal.Telemetry.PresentationFramework;
using System.ComponentModel;

namespace System.Windows.Controls
{
    /// <summary>
    /// WrapPanel is used to place child UIElements at sequential positions from left to the right
    /// and then "wrap" the lines of children from top to the bottom.
    /// 
    /// All children get the layout partition of size ItemWidth x ItemHeight.
    /// 
    /// </summary>
    [System.ComponentModel.ToolboxItem(true)]
    public class WrapPanel : Panel
    {
        //-------------------------------------------------------------------
        //
        //  Constructors
        //
        //-------------------------------------------------------------------

        #region Constructors
        static WrapPanel()
        {
            ControlsTraceLogger.AddControl(TelemetryControls.WrapPanel);
        }

        /// <summary>
        ///     Default constructor
        /// </summary>
        public WrapPanel() : base()
        {
            _orientation = (Orientation) OrientationProperty.GetDefaultValue(DependencyObjectType);
        }

        #endregion

        //-------------------------------------------------------------------
        //
        //  Public Methods
        //
        //-------------------------------------------------------------------

        #region Public Methods


        #endregion

        //-------------------------------------------------------------------
        //
        //  Public Properties + Dependency Properties's
        //
        //-------------------------------------------------------------------
      
        #region Public Properties

        private static bool IsWidthHeightValid(object value)
        {
            double v = (double)value;
            return (double.IsNaN(v)) || (v >= 0.0d && !Double.IsPositiveInfinity(v));
        }

        /// <summary>
        /// DependencyProperty for <see cref="ItemWidth" /> property.
        /// </summary>
        public static readonly DependencyProperty ItemWidthProperty =
                DependencyProperty.Register(
                        "ItemWidth", 
                        typeof(double), 
                        typeof(WrapPanel),
                        new FrameworkPropertyMetadata(
                                Double.NaN, 
                                FrameworkPropertyMetadataOptions.AffectsMeasure),
                        new ValidateValueCallback(IsWidthHeightValid));

        /// <summary>
        /// The ItemWidth and ItemHeight properties specify the size of all items in the WrapPanel. 
        /// Note that children of 
        /// WrapPanel may have their own Width/Height properties set - the ItemWidth/ItemHeight 
        /// specifies the size of "layout partition" reserved by WrapPanel for the child.
        /// If this property is not set (or set to "Auto" in markup or Double.NaN in code) - the size of layout
        /// partition is equal to DesiredSize of the child element.
        /// </summary>
        [TypeConverter(typeof(LengthConverter))]
        public double ItemWidth
        {
            get { return (double) GetValue(ItemWidthProperty); }
            set { SetValue(ItemWidthProperty, value); }
        }


        /// <summary>
        /// DependencyProperty for <see cref="ItemHeight" /> property.
        /// </summary>
        public static readonly DependencyProperty ItemHeightProperty =
                DependencyProperty.Register(
                        "ItemHeight", 
                        typeof(double), 
                        typeof(WrapPanel),
                        new FrameworkPropertyMetadata(
                                Double.NaN, 
                                FrameworkPropertyMetadataOptions.AffectsMeasure),
                        new ValidateValueCallback(IsWidthHeightValid));


        /// <summary>
        /// The ItemWidth and ItemHeight properties specify the size of all items in the WrapPanel. 
        /// Note that children of 
        /// WrapPanel may have their own Width/Height properties set - the ItemWidth/ItemHeight 
        /// specifies the size of "layout partition" reserved by WrapPanel for the child.
        /// If this property is not set (or set to "Auto" in markup or Double.NaN in code) - the size of layout
        /// partition is equal to DesiredSize of the child element.
        /// </summary>
        [TypeConverter(typeof(LengthConverter))]
        public double ItemHeight
        {
            get { return (double) GetValue(ItemHeightProperty); }
            set { SetValue(ItemHeightProperty, value); }
        }

        /// <summary>
        /// DependencyProperty for <see cref="Orientation" /> property.
        /// </summary>
        public static readonly DependencyProperty OrientationProperty =
                StackPanel.OrientationProperty.AddOwner(
                        typeof(WrapPanel),
                        new FrameworkPropertyMetadata(
                                Orientation.Horizontal,
                                FrameworkPropertyMetadataOptions.AffectsMeasure,
                                new PropertyChangedCallback(OnOrientationChanged)));

        /// <summary>
        /// Specifies dimension of children positioning in absence of wrapping.
        /// Wrapping occurs in orthogonal direction. For example, if Orientation is Horizontal, 
        /// the items try to form horizontal rows first and if needed are wrapped and form vertical stack of rows.
        /// If Orientation is Vertical, items first positioned in a vertical column, and if there is
        /// not enough space - wrapping creates additional columns in horizontal dimension.
        /// </summary>
        public Orientation Orientation
        {
            get { return _orientation; }
            set { SetValue(OrientationProperty, value); }
        }

        /// <summary>
        /// <see cref="PropertyMetadata.PropertyChangedCallback"/>
        /// </summary>
        private static void OnOrientationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            WrapPanel p = (WrapPanel)d;
            p._orientation = (Orientation) e.NewValue;
        }

        private Orientation _orientation;

        #endregion

        //-------------------------------------------------------------------
        //
        //  Protected Methods
        //
        //-------------------------------------------------------------------

        #region Protected Methods

        private struct UVSize
        {
            internal UVSize (Orientation orientation, double width, double height)
            {
                U = V = 0d;
                _orientation = orientation;
                Width = width;
                Height = height;
            }

            internal UVSize (Orientation orientation)
            {
                U = V = 0d;
                _orientation = orientation;
            }
            
            internal double U;
            internal double V;
            private Orientation _orientation;

            internal double Width
            {
                get { return (_orientation == Orientation.Horizontal ? U : V); }
                set { if(_orientation == Orientation.Horizontal) U = value; else V = value; }
            }
            internal double Height
            {
                get { return (_orientation == Orientation.Horizontal ? V : U); }
                set { if(_orientation == Orientation.Horizontal) V = value; else U = value; }
            }
        }


        /// <summary>
        /// <see cref="FrameworkElement.MeasureOverride"/>
        /// </summary>
        protected override Size MeasureOverride(Size constraint)
        {
            // WPF NT: m:Layout.Spacing between the visible items of a line, m:Layout.LineSpacing between lines and
            // m:Layout.Padding around them (WpfNt.Windows.Controls.Layout; zero when unset, so the layout is unchanged).
            double wpfNtSpacing = global::WpfNt.Windows.Controls.Layout.GetSpacing(this);
            double wpfNtLineSpacing = global::WpfNt.Windows.Controls.Layout.GetLineSpacing(this);
            Thickness wpfNtPadding = global::WpfNt.Windows.Controls.Layout.GetPadding(this);
            bool wpfNtPadded = wpfNtPadding != default(Thickness);
            if (wpfNtPadded) { constraint = global::WpfNt.Windows.Controls.Layout.Deflate(constraint, wpfNtPadding); }
            bool wpfNtLineHasVisible = false;
            int wpfNtLineItems = 0;
            int wpfNtLines = 0;

            UVSize curLineSize = new UVSize(Orientation);
            UVSize panelSize = new UVSize(Orientation);
            UVSize uvConstraint = new UVSize(Orientation, constraint.Width, constraint.Height);
            double itemWidth = ItemWidth;
            double itemHeight = ItemHeight;
            bool itemWidthSet = !double.IsNaN(itemWidth);
            bool itemHeightSet = !double.IsNaN(itemHeight);
            
            Size childConstraint = new Size(
                (itemWidthSet ?  itemWidth  : constraint.Width),
                (itemHeightSet ? itemHeight : constraint.Height));

            UIElementCollection children = InternalChildren;

            for(int i=0, count = children.Count; i<count; i++)
            {
                UIElement child = children[i] as UIElement;
                if(child == null) continue;

                //Flow passes its own constrint to children
                child.Measure(childConstraint);

                //this is the size of the child in UV space
                UVSize sz = new UVSize(
                    Orientation,
                    (itemWidthSet ?  itemWidth  : child.DesiredSize.Width),
                    (itemHeightSet ? itemHeight : child.DesiredSize.Height));

                // WPF NT: the spacing before a visible item that follows another one in its line.
                bool wpfNtVisible = child.Visibility != Visibility.Collapsed;
                double wpfNtGap = (wpfNtVisible && wpfNtLineHasVisible) ? wpfNtSpacing : 0.0;

                if (DoubleUtil.GreaterThan(curLineSize.U + wpfNtGap + sz.U, uvConstraint.U)) //need to switch to another line
                {
                    panelSize.U = Math.Max(curLineSize.U, panelSize.U);
                    panelSize.V += curLineSize.V + WpfNtLineGap(wpfNtLineItems, ref wpfNtLines, wpfNtLineSpacing);
                    curLineSize = sz;
                    wpfNtLineItems = 1;
                    wpfNtLineHasVisible = wpfNtVisible;

                    if(DoubleUtil.GreaterThan(sz.U, uvConstraint.U)) //the element is wider then the constrint - give it a separate line
                    {
                        panelSize.U = Math.Max(sz.U, panelSize.U);
                        panelSize.V += sz.V + WpfNtLineGap(1, ref wpfNtLines, wpfNtLineSpacing);
                        curLineSize = new UVSize(Orientation);
                        wpfNtLineItems = 0;
                        wpfNtLineHasVisible = false;
                    }
                }
                else //continue to accumulate a line
                {
                    curLineSize.U += wpfNtGap + sz.U;
                    curLineSize.V = Math.Max(sz.V, curLineSize.V);
                    wpfNtLineItems++;
                    wpfNtLineHasVisible |= wpfNtVisible;
                }
            }

            //the last line size, if any should be added
            panelSize.U = Math.Max(curLineSize.U, panelSize.U);
            panelSize.V += curLineSize.V + WpfNtLineGap(wpfNtLineItems, ref wpfNtLines, wpfNtLineSpacing);

            //go from UV space to W/H space
            Size wpfNtDesired = new Size(panelSize.Width, panelSize.Height);
            return wpfNtPadded ? global::WpfNt.Windows.Controls.Layout.Inflate(wpfNtDesired, wpfNtPadding) : wpfNtDesired;
        }

        /// <summary>
        /// <see cref="FrameworkElement.ArrangeOverride"/>
        /// </summary>
        protected override Size ArrangeOverride(Size finalSize)
        {
            // WPF NT: m:Layout.Spacing, m:Layout.LineSpacing and m:Layout.Padding (zero when unset).
            Size wpfNtFinalSize = finalSize;
            double wpfNtSpacing = global::WpfNt.Windows.Controls.Layout.GetSpacing(this);
            double wpfNtLineSpacing = global::WpfNt.Windows.Controls.Layout.GetLineSpacing(this);
            _wpfNtPadding = global::WpfNt.Windows.Controls.Layout.GetPadding(this);
            _wpfNtSpacing = wpfNtSpacing;
            if (_wpfNtPadding != default(Thickness)) { finalSize = global::WpfNt.Windows.Controls.Layout.Deflate(finalSize, _wpfNtPadding); }
            bool wpfNtLineHasVisible = false;
            int wpfNtLineItems = 0;
            int wpfNtLines = 0;

            int firstInLine = 0;
            double itemWidth = ItemWidth;
            double itemHeight = ItemHeight;
            double accumulatedV = 0;
            double itemU = (Orientation == Orientation.Horizontal ? itemWidth : itemHeight);
            UVSize curLineSize = new UVSize(Orientation);
            UVSize uvFinalSize = new UVSize(Orientation, finalSize.Width, finalSize.Height);
            bool itemWidthSet = !double.IsNaN(itemWidth);
            bool itemHeightSet = !double.IsNaN(itemHeight);
            bool useItemU = (Orientation == Orientation.Horizontal ? itemWidthSet : itemHeightSet);

            UIElementCollection children = InternalChildren;

            for(int i=0, count = children.Count; i<count; i++)
            {
                UIElement child = children[i] as UIElement;
                if(child == null) continue;
                
                UVSize sz = new UVSize(
                    Orientation,
                    (itemWidthSet ?  itemWidth  : child.DesiredSize.Width),
                    (itemHeightSet ? itemHeight : child.DesiredSize.Height));

                // WPF NT: the spacing before a visible item that follows another one in its line.
                bool wpfNtVisible = child.Visibility != Visibility.Collapsed;
                double wpfNtGap = (wpfNtVisible && wpfNtLineHasVisible) ? wpfNtSpacing : 0.0;

                if (DoubleUtil.GreaterThan(curLineSize.U + wpfNtGap + sz.U, uvFinalSize.U)) //need to switch to another line
                {
                    // WPF NT: a line starts below the previous non-empty line and the line spacing.
                    if (wpfNtLineItems > 0 && wpfNtLines > 0) { accumulatedV += wpfNtLineSpacing; }
                    arrangeLine(accumulatedV, curLineSize.V, firstInLine, i, useItemU, itemU);

                    accumulatedV += curLineSize.V;
                    if (wpfNtLineItems > 0) { wpfNtLines++; }
                    curLineSize = sz;
                    wpfNtLineItems = 1;
                    wpfNtLineHasVisible = wpfNtVisible;

                    if(DoubleUtil.GreaterThan(sz.U, uvFinalSize.U)) //the element is wider then the constraint - give it a separate line
                    {
                        //switch to next line which only contain one element
                        if (wpfNtLines > 0) { accumulatedV += wpfNtLineSpacing; }
                        arrangeLine(accumulatedV, sz.V, i, ++i, useItemU, itemU);

                        accumulatedV += sz.V;
                        wpfNtLines++;
                        curLineSize = new UVSize(Orientation);
                        wpfNtLineItems = 0;
                        wpfNtLineHasVisible = false;
                    }
                    firstInLine= i;
                }
                else //continue to accumulate a line
                {
                    curLineSize.U += wpfNtGap + sz.U;
                    curLineSize.V = Math.Max(sz.V, curLineSize.V);
                    wpfNtLineItems++;
                    wpfNtLineHasVisible |= wpfNtVisible;
                }
            }

            //arrange the last line, if any
            if(firstInLine < children.Count)
            {
                if (wpfNtLineItems > 0 && wpfNtLines > 0) { accumulatedV += wpfNtLineSpacing; }
                arrangeLine(accumulatedV, curLineSize.V, firstInLine, children.Count, useItemU, itemU);
            }

            return wpfNtFinalSize;
        }

        // WPF NT: the line spacing above a finished line that has items and follows another one; counts the line.
        private static double WpfNtLineGap(int lineItems, ref int lines, double lineSpacing)
        {
            if (lineItems == 0)
            {
                return 0.0;
            }

            double gap = lines > 0 ? lineSpacing : 0.0;
            lines++;
            return gap;
        }

        // WPF NT: the padding and spacing of the current arrange pass, for arrangeLine.
        private Thickness _wpfNtPadding;
        private double _wpfNtSpacing;

        private void arrangeLine(double v, double lineV, int start, int end, bool useItemU, double itemU)
        {   
            double u = 0;
            bool isHorizontal = (Orientation == Orientation.Horizontal);
            bool wpfNtAnyVisible = false;

            UIElementCollection children = InternalChildren;
            for(int i = start; i < end; i++)
            {
                UIElement child = children[i] as UIElement;
                if(child != null)
                {
                    // WPF NT: the spacing before a visible item that follows another one (zero when unset).
                    if (child.Visibility != Visibility.Collapsed)
                    {
                        if (wpfNtAnyVisible) { u += _wpfNtSpacing; }
                        wpfNtAnyVisible = true;
                    }

                    UVSize childSize = new UVSize(Orientation, child.DesiredSize.Width, child.DesiredSize.Height);
                    double layoutSlotU = (useItemU ? itemU : childSize.U);
                    child.Arrange(new Rect(
                        (isHorizontal ? u : v) + _wpfNtPadding.Left,
                        (isHorizontal ? v : u) + _wpfNtPadding.Top,
                        (isHorizontal ? layoutSlotU : lineV),
                        (isHorizontal ? lineV : layoutSlotU)));
                    u += layoutSlotU;
                }
            }
        }

        #endregion Protected Methods
    }
}

