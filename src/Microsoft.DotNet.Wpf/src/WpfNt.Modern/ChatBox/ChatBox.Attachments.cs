// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace System.Windows.Controls;

// The files that go with the next message: the add button, drop and paste (CanAttach), and the chips above the input.
public partial class ChatBox
{
    private readonly Dictionary<ChatBoxAttachmentPart, ChatBoxAttachmentChip> _chips = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ChatBoxAttachmentPart> _watched = new(ReferenceEqualityComparer.Instance);
    private int _attachmentUpdate;

    private bool AttachmentsReady => Attachments.All(a => a.IsReady);

    private bool AcceptsFiles => CanAttach && !IsReadOnly && IsEnabled;

    private void OnCanAttachChanged()
    {
        SetCurrentValue(AllowDropProperty, CanAttach);
        UpdateInput();
    }

    private void AttachmentsChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        // Progress and errors arrive from any thread.
        foreach (ChatBoxAttachmentPart gone in _watched.Where(a => !Attachments.Contains(a)).ToArray())
        {
            _watched.Remove(gone);
            gone.PropertyChanged -= AttachmentChanged;
        }

        foreach (ChatBoxAttachmentPart file in Attachments)
        {
            if (_watched.Add(file))
            {
                file.PropertyChanged += AttachmentChanged;
            }
        }

        UpdateAttachments();
    }

    private void AttachmentChanged(object sender, PropertyChangedEventArgs e)
    {
        if (Interlocked.Exchange(ref _attachmentUpdate, 1) == 0)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            {
                Volatile.Write(ref _attachmentUpdate, 0);
                UpdateAttachments();
            });
        }
    }

    private void UpdateAttachments()
    {
        UpdateInput();
        if (_attachmentPanel is null)
        {
            return;
        }

        foreach (ChatBoxAttachmentPart gone in _chips.Keys.Where(a => !Attachments.Contains(a)).ToArray())
        {
            _attachmentPanel.Children.Remove(_chips[gone]);
            _chips.Remove(gone);
        }

        int index = 0;
        foreach (ChatBoxAttachmentPart file in Attachments.Distinct())
        {
            if (!_chips.TryGetValue(file, out ChatBoxAttachmentChip chip))
            {
                _chips[file] = chip = new ChatBoxAttachmentChip(file, () => RemoveAttachment(file));
            }

            // The chips that stay are kept, with the keyboard focus.
            if (index >= _attachmentPanel.Children.Count || !ReferenceEquals(_attachmentPanel.Children[index], chip))
            {
                _attachmentPanel.Children.Remove(chip);
                _attachmentPanel.Children.Insert(index, chip);
            }

            chip.Update();
            index++;
        }

        _attachmentPanel.Visibility = Attachments.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RemoveAttachment(ChatBoxAttachmentPart file)
    {
        Attachments.Remove(file);
        FocusInput();
    }

    // -----------------------------------------------------------------------------------------------------
    // The add button
    // -----------------------------------------------------------------------------------------------------

    private async void AttachClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true };
        string[] extensions = NormalizedExtensions();
        if (extensions.Length > 0)
        {
            dialog.Filter = ControlText.Get("ChatBoxAttachFilter", null).Replace('|', ' ') + "|" + string.Join(";", extensions.Select(x => "*" + x));
        }

        // Without a nested loop: browsers cannot block.
        if (await (Window.GetWindow(this) is { } owner ? dialog.ShowDialogAsync(owner) : dialog.ShowDialogAsync()) == true)
        {
            AttachFiles(dialog.FileNames, ChatBoxAttachmentSource.Picker);
            FocusInput();
        }
    }

    private string[] NormalizedExtensions() =>
        (AllowedExtensions ?? []).Select(x => x?.Trim().TrimStart('*')).Where(x => !string.IsNullOrEmpty(x)).Select(x => x[0] == '.' ? x : "." + x).ToArray();

    /// <summary>Adds files as the user does. Returns how many were added.</summary>
    internal int AttachFiles(IEnumerable<string> paths, ChatBoxAttachmentSource source)
    {
        int added = 0;
        foreach (string path in paths ?? [])
        {
            if (string.IsNullOrEmpty(path) || Directory.Exists(path))
            {
                continue;
            }

            ChatBoxAttachmentPart file;
            try
            {
                file = ChatBoxAttachmentPart.FromFile(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // It is gone, or is not a file.
                continue;
            }

            added += Attach(file, source) ? 1 : 0;
        }

        return added;
    }

    private bool Attach(ChatBoxAttachmentPart file, ChatBoxAttachmentSource source)
    {
        string[] extensions = NormalizedExtensions();
        var e = new ChatBoxAttachmentAddingEventArgs(file, source)
        {
            Cancel = extensions.Length > 0 && !extensions.Contains(Path.GetExtension(file.Name), StringComparer.OrdinalIgnoreCase),
        };
        OnAttachmentAdding(e);
        if (e.Cancel)
        {
            return false;
        }

        Attachments.Add(file);
        if (file.Image is null && ChatBoxThumbnail.IsPicture(file.Name))
        {
            LoadThumbnail(file);
        }

        return true;
    }

    private static async void LoadThumbnail(ChatBoxAttachmentPart file)
    {
        // Large pictures take a while to decode.
        ImageSource image = await Task.Run(() => ChatBoxThumbnail.Load(file));
        file.Image ??= image;
    }

    // -----------------------------------------------------------------------------------------------------
    // Drop. The preview events come before the input, which takes text.
    // -----------------------------------------------------------------------------------------------------

    /// <inheritdoc/>
    protected override void OnPreviewDragEnter(DragEventArgs e)
    {
        base.OnPreviewDragEnter(e);
        DragFiles(e);
    }

    /// <inheritdoc/>
    protected override void OnPreviewDragOver(DragEventArgs e)
    {
        base.OnPreviewDragOver(e);
        DragFiles(e);
    }

    /// <inheritdoc/>
    protected override void OnPreviewDragLeave(DragEventArgs e)
    {
        base.OnPreviewDragLeave(e);
        Show("PART_DropHint", false);
    }

    /// <inheritdoc/>
    protected override void OnPreviewDrop(DragEventArgs e)
    {
        base.OnPreviewDrop(e);
        if (DragFiles(e))
        {
            Show("PART_DropHint", false);
            AttachFiles(e.Data.GetData(DataFormats.FileDrop) as string[], ChatBoxAttachmentSource.Drop);
            FocusInput();
        }
    }

    private bool DragFiles(DragEventArgs e)
    {
        if (e.Handled || !AcceptsFiles || e.Data?.GetDataPresent(DataFormats.FileDrop) != true)
        {
            return false;
        }

        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        Show("PART_DropHint", true);
        return true;
    }

    // -----------------------------------------------------------------------------------------------------
    // Paste: files, or a picture without text (a table of a spreadsheet has both, and is pasted as text).
    // -----------------------------------------------------------------------------------------------------

    private bool HasFilesToPaste()
    {
        try
        {
            return AcceptsFiles && (Clipboard.ContainsFileDropList() || (Clipboard.ContainsImage() && !Clipboard.ContainsText()));
        }
        catch (Runtime.InteropServices.ExternalException)
        {
            // Another application holds the clipboard.
            return false;
        }
    }

    private void InputCanPaste(object sender, CanExecuteRoutedEventArgs e)
    {
        if (e.Command == ApplicationCommands.Paste && HasFilesToPaste())
        {
            e.CanExecute = true;
            e.Handled = true;
        }
    }

    private void InputPaste(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command != ApplicationCommands.Paste || !HasFilesToPaste())
        {
            return;
        }

        e.Handled = true;
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                AttachFiles(Clipboard.GetFileDropList().Cast<string>().ToArray(), ChatBoxAttachmentSource.Paste);
            }
            else if (Clipboard.GetImage() is { } image)
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var stream = new MemoryStream();
                encoder.Save(stream);
                Attach(ChatBoxAttachmentPart.FromBytes(ControlText.Get("ChatBoxPastedImage", null), stream.ToArray()), ChatBoxAttachmentSource.Paste);
            }
        }
        catch (Runtime.InteropServices.ExternalException)
        {
            // Another application holds the clipboard: nothing is pasted, as with text.
        }
    }
}

/// <summary>A pending attachment: its picture or a document, its name, its size or error, its progress and a remove button.</summary>
internal sealed class ChatBoxAttachmentChip : Border
{
    private readonly ChatBoxAttachmentPart _file;
    private readonly Border _picture = new() { Width = 34, Height = 34, CornerRadius = new CornerRadius(4), Margin = new Thickness(5, 0, 8, 0) };
    private readonly TextBlock _name = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _detail = new() { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 };
    private readonly ProgressLine _progress = new() { Height = 3, Margin = new Thickness(0, 3, 0, 0) };
    private readonly Button _remove = new();
    private ImageSource _image;

    internal ChatBoxAttachmentChip(ChatBoxAttachmentPart file, Action remove)
    {
        _file = file;
        SetResourceReference(StyleProperty, "ChatBox.AttachmentStyle");
        _picture.SetResourceReference(BackgroundProperty, "ChatBox.HoverBrush");
        _remove.Content = new ChatBoxIcon { Source = "<svg viewBox='0 0 16 16' fill='none' stroke='currentColor' stroke-width='1.4' stroke-linecap='round'><path d='M5 5l6 6M11 5l-6 6'/></svg>", Width = 16, Height = 16 };
        _remove.SetResourceReference(StyleProperty, "ChatBox.RemoveStyle");
        _remove.Click += (s, e) => remove();
        _progress.SetResourceReference(ProgressLine.TrackProperty, "ChatBox.LineBrush");
        _progress.SetResourceReference(ProgressLine.BarProperty, "ChatBox.AccentBrush");
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _name, _detail, _progress } };
        DockPanel.SetDock(_picture, Dock.Left);
        DockPanel.SetDock(_remove, Dock.Right);
        Child = new DockPanel { Children = { _picture, _remove, texts } };
    }

    internal Button RemoveButton => _remove;

    internal string Detail => _detail.Text;

    internal bool ShowsPicture => _picture.Child is null;

    internal void Update()
    {
        _name.Text = _file.Name;
        Automation.AutomationProperties.SetName(_remove, string.Format(CultureInfo.CurrentCulture, ControlText.Get("ChatBoxRemoveAttachment", null), _file.Name));
        bool failed = _file.Error is not null;
        bool loading = !failed && _file.Progress is < 1;
        _detail.Text = _file.Error ?? (_file.Length is long length ? ChatBoxMessageList.SizeText(length) : string.Empty);
        _detail.SetResourceReference(TextBlock.ForegroundProperty, failed ? "ChatBox.DangerBrush" : "ChatBox.MutedTextBrush");
        _detail.Visibility = _detail.Text.Length > 0 && !loading ? Visibility.Visible : Visibility.Collapsed;
        _progress.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        _progress.Value = _file.Progress ?? 0;
        ToolTip = failed ? _file.Name + "\n" + _file.Error : _file.Name;
        SetResourceReference(BorderBrushProperty, failed ? "ChatBox.DangerBrush" : "ChatBox.BorderBrush");
        if (_file.Image is { } image)
        {
            if (!ReferenceEquals(image, _image))
            {
                _image = image;
                _picture.Child = null;
                _picture.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            }
        }
        else if (_picture.Child is null)
        {
            _picture.Child = new DocumentIcon();
        }
    }

    internal static void DrawProgress(DrawingContext dc, Rect bounds, double value, Color track, Color bar)
    {
        WorkflowDraw.Fill(dc, track, bounds, bounds.Height / 2);
        if (value > 0)
        {
            WorkflowDraw.Fill(dc, bar, new Rect(bounds.X, bounds.Y, Math.Max(bounds.Height, bounds.Width * value), bounds.Height), bounds.Height / 2);
        }
    }

    private sealed class DocumentIcon : FrameworkElement
    {
        internal DocumentIcon() => SetResourceReference(Documents.TextElement.ForegroundProperty, "ChatBox.MutedTextBrush");

        protected override void OnRender(DrawingContext dc) =>
            WorkflowDraw.Document(dc, (GetValue(Documents.TextElement.ForegroundProperty) as SolidColorBrush)?.Color ?? Colors.Gray, new Rect((RenderSize.Width - 14) / 2, (RenderSize.Height - 17) / 2, 14, 17), 1.2);
    }

    private sealed class ProgressLine : FrameworkElement
    {
        internal static readonly DependencyProperty TrackProperty = DependencyProperty.Register("Track", typeof(Brush), typeof(ProgressLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        internal static readonly DependencyProperty BarProperty = DependencyProperty.Register("Bar", typeof(Brush), typeof(ProgressLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        internal static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(double), typeof(ProgressLine), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        internal double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

        protected override void OnRender(DrawingContext dc) =>
            DrawProgress(dc, new Rect(RenderSize), Value, (GetValue(TrackProperty) as SolidColorBrush)?.Color ?? Colors.LightGray, (GetValue(BarProperty) as SolidColorBrush)?.Color ?? Colors.Gray);
    }
}

/// <summary>The pictures of attached files, made small enough to keep.</summary>
internal static class ChatBoxThumbnail
{
    private const int Size = 960;
    private const long LargestFile = 64L * 1024 * 1024;

    internal static bool IsPicture(string name) => Path.GetExtension(name).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp";

    /// <summary>Decodes the picture, on any thread. Returns null when it is not one.</summary>
    internal static ImageSource Load(ChatBoxAttachmentPart file)
    {
        try
        {
            if (file.Length > LargestFile)
            {
                return null;
            }

            using var content = new MemoryStream();
            using (Stream stream = file.OpenRead())
            {
                stream.CopyTo(content);
            }

            content.Position = 0;
            BitmapFrame frame = BitmapDecoder.Create(content, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            int width = frame.PixelWidth, height = frame.PixelHeight;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (Math.Max(width, height) > Size)
            {
                image.DecodePixelWidth = Math.Max(1, (int)Math.Round(width * (double)Size / Math.Max(width, height)));
            }

            content.Position = 0;
            image.Rotation = JpegRotation(content.GetBuffer().AsSpan(0, (int)content.Length));
            image.StreamSource = content;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FormatException or ArgumentException
            or InvalidOperationException or OverflowException or OutOfMemoryException or Runtime.InteropServices.ExternalException)
        {
            // Not a picture, or a broken one: it is shown as a file.
            return null;
        }
    }

    /// <summary>How a camera held the picture: the orientation of the EXIF data of a JPEG file (3, 6 or 8).</summary>
    internal static Rotation JpegRotation(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8)
        {
            return Rotation.Rotate0;
        }

        int at = 2;
        while (at + 4 <= data.Length && data[at] == 0xFF && data[at + 1] != 0xDA)
        {
            int length = (data[at + 2] << 8) | data[at + 3];
            if (length < 2 || at + 2 + length > data.Length)
            {
                break;
            }

            ReadOnlySpan<byte> segment = data.Slice(at + 4, length - 2);
            if (data[at + 1] == 0xE1 && segment.Length > 14 && segment.StartsWith("Exif\0\0"u8))
            {
                return Orientation(segment[6..]) switch { 3 => Rotation.Rotate180, 6 => Rotation.Rotate90, 8 => Rotation.Rotate270, _ => Rotation.Rotate0 };
            }

            at += 2 + length;
        }

        return Rotation.Rotate0;
    }

    private static int Orientation(ReadOnlySpan<byte> tiff)
    {
        bool little = tiff[0] == 'I';
        uint directory = Number(tiff, 4, 4, little);
        if (directory > (uint)tiff.Length - 2)
        {
            return 1;
        }

        int count = (int)Number(tiff, (int)directory, 2, little);
        for (int i = 0; i < count; i++)
        {
            int entry = (int)directory + 2 + (i * 12);
            if (entry + 12 > tiff.Length)
            {
                break;
            }

            if (Number(tiff, entry, 2, little) == 0x0112)
            {
                return (int)Number(tiff, entry + 8, 2, little);
            }
        }

        return 1;
    }

    private static uint Number(ReadOnlySpan<byte> data, int at, int size, bool little)
    {
        uint value = 0;
        for (int i = 0; i < size; i++)
        {
            value = (value << 8) | data[little ? at + size - 1 - i : at + i];
        }

        return value;
    }
}
