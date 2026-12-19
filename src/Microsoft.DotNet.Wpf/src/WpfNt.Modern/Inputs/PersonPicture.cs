// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// A person's picture in a circle: the <see cref="ProfilePicture"/>, else the initials of the
/// <see cref="DisplayName"/> (or <see cref="Initials"/>), else a person (or group, <see cref="IsGroup"/>) glyph; with a
/// badge (<see cref="BadgeNumber"/> or <see cref="BadgeText"/>) at the top right.
/// </summary>
/// <remarks>
/// <c>&lt;m:PersonPicture DisplayName="Ada Lovelace" BadgeNumber="3" Width="48" Height="48" /&gt;</c>. 100 by 100 unless
/// sized (the smaller side is the diameter). The initials are the first letters of the first and last words of the name
/// (words in parentheses or brackets are skipped). UI Automation: an image named by the display name, the badge as its
/// item status.
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public class PersonPicture : FrameworkElement, IThemed
{
    /// <summary>The person's name.</summary>
    public static readonly DependencyProperty DisplayNameProperty = DependencyProperty.Register(
        nameof(DisplayName), typeof(string), typeof(PersonPicture), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The initials shown (null: from <see cref="DisplayName"/>).</summary>
    public static readonly DependencyProperty InitialsProperty = DependencyProperty.Register(
        nameof(Initials), typeof(string), typeof(PersonPicture), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The picture (filling the circle).</summary>
    public static readonly DependencyProperty ProfilePictureProperty = DependencyProperty.Register(
        nameof(ProfilePicture), typeof(ImageSource), typeof(PersonPicture), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>A number in the badge (0: no badge).</summary>
    public static readonly DependencyProperty BadgeNumberProperty = DependencyProperty.Register(
        nameof(BadgeNumber), typeof(int), typeof(PersonPicture), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>A text in the badge (when there is no <see cref="BadgeNumber"/>).</summary>
    public static readonly DependencyProperty BadgeTextProperty = DependencyProperty.Register(
        nameof(BadgeText), typeof(string), typeof(PersonPicture), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Whether it stands for a group (the glyph is a group's).</summary>
    public static readonly DependencyProperty IsGroupProperty = DependencyProperty.Register(
        nameof(IsGroup), typeof(bool), typeof(PersonPicture), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Initializes a new instance of the <see cref="PersonPicture"/> class.</summary>
    public PersonPicture()
    {
        NavigationTheme.Watch(this);
    }

    /// <summary>Gets or sets the person's name.</summary>
    public string DisplayName
    {
        get => (string)GetValue(DisplayNameProperty);
        set => SetValue(DisplayNameProperty, value);
    }

    /// <summary>Gets or sets the initials shown.</summary>
    public string Initials
    {
        get => (string)GetValue(InitialsProperty);
        set => SetValue(InitialsProperty, value);
    }

    /// <summary>Gets or sets the picture.</summary>
    public ImageSource ProfilePicture
    {
        get => (ImageSource)GetValue(ProfilePictureProperty);
        set => SetValue(ProfilePictureProperty, value);
    }

    /// <summary>Gets or sets the number in the badge.</summary>
    public int BadgeNumber
    {
        get => (int)GetValue(BadgeNumberProperty);
        set => SetValue(BadgeNumberProperty, value);
    }

    /// <summary>Gets or sets the text in the badge.</summary>
    public string BadgeText
    {
        get => (string)GetValue(BadgeTextProperty);
        set => SetValue(BadgeTextProperty, value);
    }

    /// <summary>Gets or sets whether it stands for a group.</summary>
    public bool IsGroup
    {
        get => (bool)GetValue(IsGroupProperty);
        set => SetValue(IsGroupProperty, value);
    }

    /// <summary>The initials shown: <see cref="Initials"/>, else from <see cref="DisplayName"/> (null: none).</summary>
    public string DisplayedInitials => !string.IsNullOrWhiteSpace(Initials) ? Initials.Trim() : InitialsOf(DisplayName);

    /// <summary>The badge's text (null: no badge).</summary>
    internal string Badge => BadgeNumber > 0 ? (BadgeNumber > 99 ? "99+" : BadgeNumber.ToString(CultureInfo.CurrentCulture)) : string.IsNullOrEmpty(BadgeText) ? null : BadgeText;

    /// <summary>The initials of a name: the first letters of its first and last words (parenthesized words skipped).</summary>
    public static string InitialsOf(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var words = new List<string>();
        int depth = 0;
        foreach (string word in name.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
        {
            bool opens = word[0] is '(' or '[' or '{';
            if (opens)
            {
                depth++;
            }

            if (depth == 0 && char.IsLetterOrDigit(word, 0))
            {
                words.Add(word);
            }

            if (word[^1] is ')' or ']' or '}')
            {
                depth = Math.Max(0, depth - 1);
            }
        }

        if (words.Count == 0)
        {
            return null;
        }

        static string First(string word) => StringInfo.GetNextTextElement(word, 0).ToUpper(CultureInfo.CurrentCulture);
        return words.Count == 1 ? First(words[0]) : First(words[0]) + First(words[^1]);
    }

    void IThemed.OnThemeChanged() => InvalidateVisual();

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new PersonPictureAutomationPeer(this);

    /// <inheritdoc />
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ModernTheme.IsDarkProperty)
        {
            InvalidateVisual();
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsNaN(Width) ? 100 : Width, h = double.IsNaN(Height) ? 100 : Height;
        return new Size(Math.Min(w, availableSize.Width), Math.Min(h, availableSize.Height));
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(RenderSize.Width, RenderSize.Height);
        if (size <= 0)
        {
            return;
        }

        var center = new Point(RenderSize.Width / 2, RenderSize.Height / 2);
        double radius = size / 2;
        var circle = new EllipseGeometry(center, radius, radius);
        NavigationLook look = NavigationTheme.Look(this);
        Brush background = NavigationTheme.Brush(this, "PersonPicture.Background", "#E5E7EB", "#374151");
        Brush foreground = NavigationTheme.Brush(this, "PersonPicture.Foreground", "#374151", "#E5E7EB");

        if (ProfilePicture is { } picture && picture.Width > 0 && picture.Height > 0)
        {
            // Uniform to fill, centered, clipped to the circle.
            double scale = Math.Max(size / picture.Width, size / picture.Height);
            double w = picture.Width * scale, h = picture.Height * scale;
            dc.PushClip(circle);
            dc.DrawRectangle(background, null, new Rect(center.X - radius, center.Y - radius, size, size));
            dc.DrawImage(picture, new Rect(center.X - (w / 2), center.Y - (h / 2), w, h));
            dc.Pop();
        }
        else
        {
            dc.DrawGeometry(background, null, circle);
            string initials = IsGroup ? null : DisplayedInitials;
            if (initials is not null)
            {
                var text = new FormattedText(initials, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(Documents.TextElement.GetFontFamily(this), FontStyles.Normal, look == NavigationLook.Ios ? FontWeights.Medium : FontWeights.SemiBold, FontStretches.Normal),
                    Math.Max(1, size * 0.4), foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                text.MaxTextWidth = size * 0.9;
                text.MaxLineCount = 1;
                dc.DrawText(text, new Point(center.X - (text.Width / 2), center.Y - (text.Height / 2)));
            }
            else
            {
                // The person or group glyph, outlined, half the circle.
                Symbol symbol = IsGroup ? Symbol.People : Symbol.Contact;
                Geometry glyph = SymbolIcon.GetGeometry(symbol).Clone();
                Rect bounds = glyph.Bounds;
                double target = size * 0.5, k = target / Math.Max(bounds.Width, bounds.Height);
                var transform = new TransformGroup();
                transform.Children.Add(new TranslateTransform(-bounds.X - (bounds.Width / 2), -bounds.Y - (bounds.Height / 2)));
                transform.Children.Add(new ScaleTransform(k, k));
                transform.Children.Add(new TranslateTransform(center.X, center.Y));
                glyph.Transform = transform;
                dc.DrawGeometry(Symbols.IsFilled(symbol) ? foreground : null, new Pen(foreground, Math.Max(1, 1.75 * target / 20)) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, glyph);
            }
        }

        if (Badge is { } badge)
        {
            Color fill = look == NavigationLook.Fluent
                ? NavigationTheme.Accent(this, "PersonPicture.Badge", "#2563EB", "#60A5FA")
                : NavigationTheme.Color(this, "PersonPicture.Badge", "#2563EB", "#60A5FA");
            Brush ring = NavigationTheme.Brush(this, "PersonPicture.BadgeRing", "#FFFFFF", "#111827");
            double height = Math.Max(14, size * 0.3);
            var text = new FormattedText(badge, CultureInfo.CurrentUICulture, FlowDirection,
                new Typeface(Documents.TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                height * 0.6, NavigationTheme.Brush(this, "PersonPicture.BadgeText", "#FFFFFF", "#111827"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double width = Math.Max(height, text.Width + (height * 0.5));

            // On the circle at 45 degrees (the top right).
            var at = new Point(center.X + (radius * 0.7071), center.Y - (radius * 0.7071));
            var pill = new Rect(Math.Min(at.X - (height / 2), RenderSize.Width - width), Math.Max(0, at.Y - (height / 2)), width, height);
            double border = Math.Max(1.5, height / 10);
            var outer = pill;
            outer.Inflate(border, border);
            dc.DrawRoundedRectangle(ring, null, outer, outer.Height / 2, outer.Height / 2);
            dc.DrawRoundedRectangle(new SolidColorBrush(fill), null, pill, height / 2, height / 2);
            dc.DrawText(text, new Point(pill.X + ((pill.Width - text.Width) / 2), pill.Y + ((pill.Height - text.Height) / 2)));
        }
    }

    private sealed class PersonPictureAutomationPeer : ModernAutomationPeer
    {
        private readonly PersonPicture _owner;

        public PersonPictureAutomationPeer(PersonPicture owner)
            : base(owner, AutomationControlType.Image) => _owner = owner;

        internal override string DefaultName => _owner.DisplayName ?? (_owner.IsGroup ? "Group" : "Person");

        internal override string DefaultItemStatus => _owner.Badge;

        internal override bool IncludeElementChildren => false;
    }
}
