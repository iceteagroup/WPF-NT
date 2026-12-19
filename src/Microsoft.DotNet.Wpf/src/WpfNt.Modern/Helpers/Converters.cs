// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace System.Windows.Controls.Modern;

/// <summary>
/// True (or a non-null value with <see cref="CollapsedWhenNull"/>) to <see cref="Visibility.Visible"/>, else
/// <see cref="Visibility.Collapsed"/> (<see cref="Hidden"/>: <see cref="Visibility.Hidden"/>); <see cref="Invert"/> swaps them.
/// Converts back.
/// </summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    /// <summary>Gets or sets whether true means collapsed.</summary>
    public bool Invert { get; set; }

    /// <summary>Gets or sets whether a null value is collapsed and any other value visible (for non-boolean values).</summary>
    public bool CollapsedWhenNull { get; set; }

    /// <summary>Gets or sets whether "not visible" is <see cref="Visibility.Hidden"/> (keeps its space) instead of collapsed.</summary>
    public bool Hidden { get; set; }

    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool visible = value is bool b ? b : CollapsedWhenNull ? value is not null : value is not null && !Equals(value, false);
        if (Invert)
        {
            visible = !visible;
        }

        return visible ? Visibility.Visible : Hidden ? Visibility.Hidden : Visibility.Collapsed;
    }

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility v ? (v == Visibility.Visible) != Invert : DependencyProperty.UnsetValue;
}

/// <summary>Whether a value is null (<see cref="Invert"/>: not null).</summary>
public sealed class IsNullConverter : IValueConverter
{
    /// <summary>Gets or sets whether the result is negated (is not null).</summary>
    public bool Invert { get; set; }

    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (value is null) != Invert;

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}

/// <summary>Whether a value is not null.</summary>
public sealed class IsNotNullConverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not null;

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}

/// <summary>Negates a boolean (both ways).</summary>
public sealed class NotConverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        bool b => !b,

        // Other values as the selector-style dialects' ! does: null, zero and the empty string are false.
        null => true,
        string s => s.Length == 0,
        IConvertible number when number.GetTypeCode() is >= TypeCode.SByte and <= TypeCode.Decimal => number.ToDouble(CultureInfo.InvariantCulture) == 0,
        _ => DependencyProperty.UnsetValue,
    };

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is bool b ? !b : DependencyProperty.UnsetValue;
}

/// <summary>True when every value of a multi-binding is true (<see cref="Invert"/>: negated).</summary>
public sealed class AndConverter : IMultiValueConverter
{
    /// <summary>Gets or sets whether the result is negated.</summary>
    public bool Invert { get; set; }

    /// <inheritdoc />
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) => values.All(v => v is true) != Invert;

    /// <inheritdoc />
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => null;
}

/// <summary>True when any value of a multi-binding is true (<see cref="Invert"/>: negated).</summary>
public sealed class OrConverter : IMultiValueConverter
{
    /// <summary>Gets or sets whether the result is negated.</summary>
    public bool Invert { get; set; }

    /// <inheritdoc />
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) => values.Any(v => v is true) != Invert;

    /// <inheritdoc />
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => null;
}

/// <summary>
/// Whether a value equals the converter parameter (or <see cref="Value"/>); compared as text when the types differ
/// (<c>ConverterParameter=Shipped</c> against an enum). <see cref="Invert"/>: not equal. Converts true back to the
/// parameter (radio buttons over an enum).
/// </summary>
public sealed class EqualsConverter : IValueConverter
{
    /// <summary>Gets or sets the value compared with (when no converter parameter is given).</summary>
    public object Value { get; set; }

    /// <summary>Gets or sets whether the result is negated.</summary>
    public bool Invert { get; set; }

    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => AreEqual(value, parameter ?? Value) != Invert;

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        object compared = parameter ?? Value;
        if (value is not bool b || b == Invert || compared is null)
        {
            return Binding.DoNothing;
        }

        Type type = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (type.IsInstanceOfType(compared))
        {
            return compared;
        }

        return type.IsEnum ? Enum.Parse(type, compared.ToString(), true) : System.Convert.ChangeType(compared, type, CultureInfo.InvariantCulture);
    }

    internal static bool AreEqual(object a, object b)
    {
        if (Equals(a, b))
        {
            return true;
        }

        return a is not null && b is not null && string.Equals(System.Convert.ToString(a, CultureInfo.InvariantCulture), System.Convert.ToString(b, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Whether a value differs from the converter parameter (or <see cref="Value"/>).</summary>
public sealed class NotEqualsConverter : IValueConverter
{
    /// <summary>Gets or sets the value compared with (when no converter parameter is given).</summary>
    public object Value { get; set; }

    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => !EqualsConverter.AreEqual(value, parameter ?? Value);

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}

/// <summary>Whether a string is null or empty (<see cref="Invert"/>: has text; <see cref="WhiteSpace"/>: blank counts as empty).</summary>
public sealed class StringIsNullOrEmptyConverter : IValueConverter
{
    /// <summary>Gets or sets whether the result is negated.</summary>
    public bool Invert { get; set; }

    /// <summary>Gets or sets whether white space counts as empty.</summary>
    public bool WhiteSpace { get; set; }

    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        string text = value as string ?? value?.ToString();
        return (WhiteSpace ? string.IsNullOrWhiteSpace(text) : string.IsNullOrEmpty(text)) != Invert;
    }

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}

/// <summary>A converter from functions: <c>new FuncValueConverter&lt;int, string&gt;(n =&gt; $"{n} items")</c>.</summary>
public sealed class FuncValueConverter<TIn, TOut> : IValueConverter
{
    private readonly Func<TIn, TOut> _convert;
    private readonly Func<TOut, TIn> _convertBack;

    /// <summary>Initializes a converter (<paramref name="convertBack"/>: optional).</summary>
    public FuncValueConverter(Func<TIn, TOut> convert, Func<TOut, TIn> convertBack = null)
    {
        _convert = convert ?? throw new ArgumentNullException(nameof(convert));
        _convertBack = convertBack;
    }

    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is TIn input ? _convert(input) : value is null && default(TIn) is null ? _convert(default) : DependencyProperty.UnsetValue;

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        _convertBack is not null && (value is TOut output || (value is null && default(TOut) is null)) ? _convertBack((TOut)value) : DependencyProperty.UnsetValue;
}

/// <summary>
/// An application package URI (<c>ms-appx:///Assets/logo.png</c>) to WPF's (<c>pack://application:,,,/Assets/logo.png</c>):
/// a <see cref="Uri"/>, a string, or an <see cref="ImageSource"/> when the target is one.
/// </summary>
public sealed class AppPackageUriConverter : IValueConverter
{
    /// <summary>
    /// The WPF URI of an application package URI (other URIs unchanged): <c>ms-appx:///path</c> to a pack URI of the
    /// application, <c>ms-appdata:///local/path</c> to a file URI in the user's local application data, under the
    /// application's name.
    /// </summary>
    public static Uri ToPackUri(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        const string Local = "ms-appdata:///local/";
        if (uri.StartsWith(Local, StringComparison.OrdinalIgnoreCase))
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "WpfNtApp");
            return new Uri(Path.Combine(folder, uri.Substring(Local.Length).Replace('/', Path.DirectorySeparatorChar)), UriKind.Absolute);
        }

        foreach (string scheme in new[] { "ms-appx:///", "ms-appx://" })
        {
            if (uri.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
            {
                return new Uri("pack://application:,,,/" + uri.Substring(scheme.Length).TrimStart('/'), UriKind.Absolute);
            }
        }

        return new Uri(uri, UriKind.RelativeOrAbsolute);
    }

    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        string text = value is Uri u ? u.OriginalString : value as string;
        if (text is null)
        {
            return value;
        }

        Uri uri = ToPackUri(text);
        if (targetType is not null && typeof(ImageSource).IsAssignableFrom(targetType))
        {
            return new BitmapImage(uri);
        }

        return targetType == typeof(string) ? uri.OriginalString : uri;
    }

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}

/// <summary>Shared instances of the converters, for <c>{x:Static m:Converters.Not}</c>.</summary>
public static class Converters
{
    /// <summary>True to visible, false to collapsed.</summary>
    public static readonly IValueConverter BoolToVisibility = new BoolToVisibilityConverter();

    /// <summary>True to collapsed, false to visible.</summary>
    public static readonly IValueConverter BoolToVisibilityInverted = new BoolToVisibilityConverter { Invert = true };

    /// <summary>Null to collapsed, a value to visible.</summary>
    public static readonly IValueConverter NullToCollapsed = new BoolToVisibilityConverter { CollapsedWhenNull = true };

    /// <summary>Whether null.</summary>
    public static readonly IValueConverter IsNull = new IsNullConverter();

    /// <summary>Whether not null.</summary>
    public static readonly IValueConverter IsNotNull = new IsNotNullConverter();

    /// <summary>Negates a boolean.</summary>
    public static readonly IValueConverter Not = new NotConverter();

    /// <summary>All true.</summary>
    public static readonly IMultiValueConverter And = new AndConverter();

    /// <summary>Any true.</summary>
    public static readonly IMultiValueConverter Or = new OrConverter();

    /// <summary>Equal to the parameter.</summary>
    public static readonly IValueConverter EqualsParameter = new EqualsConverter();

    /// <summary>Not equal to the parameter.</summary>
    public static readonly IValueConverter NotEqualsParameter = new NotEqualsConverter();

    /// <summary>Null or empty text.</summary>
    public static readonly IValueConverter StringIsNullOrEmpty = new StringIsNullOrEmptyConverter();

    /// <summary>An application package URI to WPF's.</summary>
    public static readonly IValueConverter AppPackageUri = new AppPackageUriConverter();
}

/// <summary>
/// A binding source for places outside the element tree (a column of a <c>DataGrid</c>, a context menu, a tooltip):
/// put it in the resources of an element in the tree, bind <see cref="Data"/> there, and bind to it with
/// <c>Source={StaticResource Proxy}, Path=Data.Property</c>.
/// </summary>
public sealed class BindingProxy : Freezable
{
    /// <summary>The data (bound in the element's resources: it gets their data context).</summary>
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(object), typeof(BindingProxy), new UIPropertyMetadata(null));

    /// <summary>Gets or sets the data.</summary>
    public object Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <inheritdoc />
    protected override Freezable CreateInstanceCore() => new BindingProxy();
}

/// <summary>Data templates built by code: <c>FuncDataTemplate.Create&lt;Order&gt;(order =&gt; new OrderCard(order))</c>.</summary>
public static class FuncDataTemplate
{
    /// <summary>A template whose content is built by <paramref name="build"/> for each item (its data context).</summary>
    public static DataTemplate Create(Func<object, FrameworkElement> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        var factory = new FrameworkElementFactory(typeof(FuncPresenter));
        factory.SetValue(FuncPresenter.BuilderProperty, build);
        var template = new DataTemplate { VisualTree = factory };
        template.Seal();
        return template;
    }

    /// <summary>A template for items of type <typeparamref name="T"/> (others show nothing).</summary>
    public static DataTemplate Create<T>(Func<T, FrameworkElement> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        DataTemplate template = Create(item => item is T typed ? build(typed) : null);
        return template;
    }

    /// <summary>Builds its child from its data context with its builder.</summary>
    internal sealed class FuncPresenter : Decorator
    {
        public static readonly DependencyProperty BuilderProperty = DependencyProperty.Register(
            "Builder", typeof(Func<object, FrameworkElement>), typeof(FuncPresenter), new PropertyMetadata(null, (d, e) => ((FuncPresenter)d).Build()));

        public FuncPresenter() => DataContextChanged += (s, e) => Build();

        private void Build()
        {
            if (GetValue(BuilderProperty) is Func<object, FrameworkElement> builder)
            {
                Child = builder(DataContext);
            }
        }
    }
}

/// <summary>
/// A template selector built in code: the first rule whose match is true builds the item's content.
/// </summary>
/// <remarks>
/// <code language="csharp"><![CDATA[
/// list.ItemTemplateSelector = new CodeDataTemplateSelector()
///     .Add<Folder>(f => new FolderRow(f))
///     .Add(item => item is File { IsImage: true }, item => new ImageRow((File)item))
///     .Default(item => new TextBlock { Text = item?.ToString() });
/// ]]></code>
/// </remarks>
public sealed class CodeDataTemplateSelector : DataTemplateSelector
{
    private readonly List<(Func<object, bool> Match, DataTemplate Template)> _rules = new();
    private DataTemplate _default;

    /// <summary>Adds a rule.</summary>
    public CodeDataTemplateSelector Add(Func<object, bool> match, Func<object, FrameworkElement> build)
    {
        ArgumentNullException.ThrowIfNull(match);
        _rules.Add((match, FuncDataTemplate.Create(build)));
        return this;
    }

    /// <summary>Adds a rule for the items of a type.</summary>
    public CodeDataTemplateSelector Add<T>(Func<T, FrameworkElement> build)
    {
        _rules.Add((item => item is T, FuncDataTemplate.Create(build)));
        return this;
    }

    /// <summary>Adds a rule with a template (from resources, say).</summary>
    public CodeDataTemplateSelector Add(Func<object, bool> match, DataTemplate template)
    {
        ArgumentNullException.ThrowIfNull(match);
        _rules.Add((match, template));
        return this;
    }

    /// <summary>Sets the content of items no rule matches.</summary>
    public CodeDataTemplateSelector Default(Func<object, FrameworkElement> build)
    {
        _default = FuncDataTemplate.Create(build);
        return this;
    }

    /// <inheritdoc />
    public override DataTemplate SelectTemplate(object item, DependencyObject container)
    {
        foreach ((Func<object, bool> match, DataTemplate template) in _rules)
        {
            if (match(item))
            {
                return template;
            }
        }

        return _default ?? base.SelectTemplate(item, container);
    }
}

/// <summary>
/// Views for view models by convention: <c>OrdersViewModel</c> shows as <c>OrdersView</c> (or <c>OrdersPage</c>, or
/// <c>Orders</c>) of the same namespace and assembly, unless registered otherwise. A template selector:
/// <c>ContentTemplateSelector="{x:Static m:ViewLocator.Default}"</c>. Views come from
/// <see cref="Navigator.ServiceProvider"/> when set, and get the view model as their data context.
/// </summary>
public sealed class ViewLocator : DataTemplateSelector
{
    private readonly Dictionary<Type, Type> _views = new();
    private readonly Dictionary<Type, DataTemplate> _templates = new();

    /// <summary>Gets the shared locator.</summary>
    public static ViewLocator Default { get; } = new();

    /// <summary>Registers the view of a view model type.</summary>
    public ViewLocator Register(Type viewModelType, Type viewType)
    {
        ArgumentNullException.ThrowIfNull(viewModelType);
        ArgumentNullException.ThrowIfNull(viewType);
        _views[viewModelType] = viewType;
        _templates.Remove(viewModelType);
        return this;
    }

    /// <summary>Registers the view of a view model type.</summary>
    public ViewLocator Register<TViewModel, TView>() where TView : FrameworkElement => Register(typeof(TViewModel), typeof(TView));

    /// <summary>The view type of a view model type (registered, else by convention; null: none).</summary>
    public Type ViewTypeOf(Type viewModelType)
    {
        ArgumentNullException.ThrowIfNull(viewModelType);
        if (_views.TryGetValue(viewModelType, out Type registered))
        {
            return registered;
        }

        string name = viewModelType.FullName ?? viewModelType.Name;
        if (!name.EndsWith("ViewModel", StringComparison.Ordinal))
        {
            return null;
        }

        string stem = name.Substring(0, name.Length - "ViewModel".Length);
        foreach (string candidate in new[] { stem + "View", stem + "Page", stem, stem.Replace(".ViewModels.", ".Views.") + "View", stem.Replace(".ViewModels.", ".Views.") })
        {
            if (viewModelType.Assembly.GetType(candidate, false) is { } view && typeof(FrameworkElement).IsAssignableFrom(view))
            {
                return view;
            }
        }

        return null;
    }

    /// <summary>Creates the view of a view model (its data context set), or null.</summary>
    public FrameworkElement CreateView(object viewModel)
    {
        if (viewModel is null || ViewTypeOf(viewModel.GetType()) is not { } type)
        {
            return null;
        }

        var view = (FrameworkElement)Navigator.CreateView(type);
        view.DataContext = viewModel;
        return view;
    }

    /// <inheritdoc />
    public override DataTemplate SelectTemplate(object item, DependencyObject container)
    {
        if (item is null || ViewTypeOf(item.GetType()) is null)
        {
            return base.SelectTemplate(item, container);
        }

        Type type = item.GetType();
        if (!_templates.TryGetValue(type, out DataTemplate template))
        {
            template = FuncDataTemplate.Create(vm => vm is null ? null : (FrameworkElement)Navigator.CreateView(ViewTypeOf(vm.GetType())));
            _templates[type] = template;
        }

        return template;
    }
}
