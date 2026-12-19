// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using Acme;
using Acme.Controls;
using Acme.Controls.Primitives;
using Acme.Media;
using Acme.Threading;

namespace SelectorApp.Controls;

public class Badge : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty = AcmeProperty.Register<Badge, string?>(nameof(Text));

    public static readonly StyledProperty<IBrush?> FillProperty = AcmeProperty.Register<Badge, IBrush?>(nameof(Fill), defaultValue: Brushes.Red);

    public static readonly StyledProperty<int> CountProperty = AcmeProperty.Register<Badge, int>(nameof(Count), 0, coerce: (o, v) => Math.Max(0, v));

    public static readonly DirectProperty<Badge, bool> IsEmptyProperty = AcmeProperty.RegisterDirect<Badge, bool>(nameof(IsEmpty), o => o.IsEmpty);

    private bool _isEmpty = true;

    static Badge()
    {
        AffectsRender<Badge>(FillProperty, CountProperty);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public int Count
    {
        get { return GetValue(CountProperty); }
        set { SetValue(CountProperty, value); }
    }

    public bool IsEmpty
    {
        get => _isEmpty;
        private set => SetAndRaise(IsEmptyProperty, ref _isEmpty, value);
    }

    public double Diameter => Math.Min(Bounds.Width, Bounds.Height);

    protected override void OnPropertyChanged(AcmePropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CountProperty)
        {
            IsEmpty = change.GetNewValue<int>() == 0;
            IsVisible = !IsEmpty;
        }
    }

    public void Flash()
    {
        Dispatcher.UIThread.Post(() => Fill = Brush.Parse("#FF0000"));
        var window = TopLevel.GetTopLevel(this);
        Classes.Add("flashing");
    }
}
