// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Docking;

/// <summary>A text that is open. Nothing here knows of panes.</summary>
public sealed class Document(string name, string text) : INotifyPropertyChanged
{
    private string _text = text;
    private bool _changed;

    /// <summary>What the layout knows it by.</summary>
    public string Name { get; } = name;

    /// <summary>The title of its tab.</summary>
    public string Title => _changed ? Name + " *" : Name;

    /// <summary>The content.</summary>
    public string Text
    {
        get => _text;
        set
        {
            _text = value;
            _changed = true;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
        }
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;
}

/// <summary>The files, the open documents and the one the user works in.</summary>
public sealed class Editor : INotifyPropertyChanged
{
    private Document _current;

    /// <summary>All files of the project.</summary>
    public string[] Files { get; } = ["readme.md", "invoice.cs", "customer.cs", "orders.sql", "notes.txt", "theme.xaml"];

    /// <summary>The open documents: opening is adding, closing a tab removes it.</summary>
    public ObservableCollection<Document> Open { get; } = [];

    /// <summary>What happened.</summary>
    public ObservableCollection<string> Log { get; } = [];

    /// <summary>The document the user works in.</summary>
    public Document Current
    {
        get => _current;
        set
        {
            if (_current != value)
            {
                _current = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Current)));
            }
        }
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>Opens a file, or shows it when it is open.</summary>
    public void Show(string file)
    {
        if (!Files.Contains(file))
        {
            return;
        }

        Document document = Open.FirstOrDefault(d => d.Name == file);
        if (document is null)
        {
            Open.Add(document = new Document(file, $"This is {file}.\n\nDrag its tab beside another one, or out of the window."));
            Log.Add($"{DateTime.Now:T}  opened {file}");
        }

        Current = document;
    }
}
