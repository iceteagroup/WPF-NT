// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls;
using System.Windows.Input;
using RelayCrm.Controls;
using RelayCrm.Services;

namespace RelayCrm.ViewModels;

/// <summary>
/// Base of the page view models (the Wisej views, <c>UserControl, IRefreshable</c>): the navigation item the page
/// belongs to, its title and the reload (<see cref="Refresh"/>, the Wisej <c>RefreshData</c>).
/// </summary>
public abstract class PageViewModel : ObservableObject
{
    /// <summary>The navigation item the page belongs to (a contact's page belongs to Contacts).</summary>
    public abstract Page Page { get; }

    /// <summary>The page title of the header.</summary>
    public virtual string Title => Page.ToString();

    /// <summary>Whether the page is a record opened from its list (the shell shows Back).</summary>
    public virtual bool IsDetail => false;

    /// <summary>Reloads the page's data (Alt+R, after a dialog changed data, when coming back from a record).</summary>
    public abstract void Refresh();

    /// <summary>Called once when the page is first shown (the Wisej Load event).</summary>
    public virtual void OnShown()
    {
    }
}

/// <summary>Base of the dialog view models: the title, and closing with a result (the window follows <see cref="CloseRequested"/>).</summary>
public abstract class DialogViewModel : ValidatableObject
{
    private string _title;

    protected DialogViewModel()
    {
        CancelCommand = new RelayCommand(() => Close(false));
    }

    /// <summary>The caption of the dialog.</summary>
    public string Title
    {
        get => _title;
        protected set => Set(ref _title, value);
    }

    /// <summary>Raised when the dialog should close with a result.</summary>
    public event EventHandler<bool?> CloseRequested;

    /// <summary>Closes the dialog (Escape, Cancel).</summary>
    public ICommand CancelCommand { get; }

    /// <summary>Closes the dialog with <paramref name="result"/> (DialogResult).</summary>
    public void Close(bool? result) => CloseRequested?.Invoke(this, result);
}

/// <summary>An entry of an activity timeline (the <c>TimelineItem</c>s the Wisej views fill), bound as the timeline's data source.</summary>
public sealed record TimelineEntry(DateTime? Time, string Title, string Description, string Icon, TimelineTone Tone, object Tag)
{
    /// <summary>An entry with a Bootstrap icon name (made an SVG for the timeline).</summary>
    public static TimelineEntry Create(DateTime? time, string title, string description, string icon, TimelineTone tone, object tag) =>
        new(time, title, description, Glyphs.Svg(icon), tone, tag);
}

/// <summary>A count shown next to a quick filter chip (the Wisej <c>Segment.Count</c>).</summary>
public sealed class QuickFilter : ObservableObject
{
    private int _count;

    public QuickFilter(string text) => Text = text;

    public string Text { get; }

    public int Count
    {
        get => _count;
        set => Set(ref _count, value);
    }
}
