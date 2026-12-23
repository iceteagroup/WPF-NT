// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using MS.Internal;
using FileDropEvent = global::WpfNt.Platform.Windowing.FileDropEvent;
using FileDropEventKind = global::WpfNt.Platform.Windowing.FileDropEventKind;
using KeyModifiers = global::WpfNt.Platform.Windowing.KeyModifiers;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// The drop target of a platform window (WPF NT's <c>OleDropTarget</c>, registered by <c>HwndSource</c> with OLE on
    /// Win32): turns the system's drag-and-drop events into WPF's DragEnter, DragOver, DragLeave and Drop routed
    /// events (preview, then bubble) on the element under the point that allows drops, with a data object holding
    /// <see cref="DataFormats.FileDrop"/> (and <c>FileNameW</c>/<c>FileName</c>), as OLE delivers files dragged from a
    /// file manager, or the dropped text (<see cref="DataFormats.UnicodeText"/>, also as <see cref="DataFormats.Text"/>).
    /// Elements that do not handle the events get OLE's default effect.
    /// </summary>
    internal sealed class PlatformDropTarget
    {
        // Files from a file manager: copy is what a drop target normally does with them; a link is offered too.
        private const DragDropEffects FileEffects = DragDropEffects.Copy | DragDropEffects.Link;

        // Text from another application: copy or move (what OLE sources such as browsers and editors offer).
        private const DragDropEffects TextEffects = DragDropEffects.Copy | DragDropEffects.Move;

        private readonly PresentationSource _source;
        private DataObject _data;
        private DependencyObject _lastTarget;
        private Point _lastClient; // where the drag was last, in the client area: a leave event has no position of its own
        private DragDropEffects _allowed;
        private bool _local;

        internal PlatformDropTarget(PresentationSource source) => _source = source;

        /// <summary>Handles a platform file drag-and-drop event; returns whether the target accepts the files.</summary>
        internal bool Handle(in FileDropEvent e) => HandleEffect(e) != DragDropEffects.None;

        /// <summary>
        /// Handles a platform drag-and-drop event; returns the effect the element under the point chose (None when no
        /// element accepts the data). A drag started by this application (<see cref="PlatformDragSource"/>) carries its
        /// own data object, with every format, and its allowed effects.
        /// </summary>
        internal DragDropEffects HandleEffect(in FileDropEvent e)
        {
            DragDropKeyStates keys = KeyStates(e.Modifiers, e.Kind != FileDropEventKind.Drop);
            Point client = new(e.X, e.Y);
            switch (e.Kind)
            {
                case FileDropEventKind.Enter:
                {
                    _data = CreateData(e);
                    _lastClient = client;
                    DependencyObject target = GetCurrentTarget(client, out Point point);
                    _lastTarget = target;
                    return target is not null ? Raise(DragDrop.DragEnterEvent, keys, target, point) : DragDropEffects.None;
                }

                case FileDropEventKind.Over:
                {
                    if (_data is null)
                    {
                        // A system that reports no enter: the first move enters.
                        return HandleEffect(e with { Kind = FileDropEventKind.Enter });
                    }

                    UpdateFiles(e.Files);
                    _lastClient = client;
                    DependencyObject target = GetCurrentTarget(client, out Point point);
                    if (target is null)
                    {
                        Leave(keys);
                        return DragDropEffects.None;
                    }

                    if (!ReferenceEquals(target, _lastTarget))
                    {
                        Leave(keys);
                        _lastTarget = target;
                        return Raise(DragDrop.DragEnterEvent, keys, target, point);
                    }

                    return Raise(DragDrop.DragOverEvent, keys, target, point);
                }

                case FileDropEventKind.Leave:
                    Leave(keys);
                    _data = null;
                    return DragDropEffects.None;

                case FileDropEventKind.Drop:
                {
                    if (_data is null)
                    {
                        _data = CreateData(e);
                    }
                    else
                    {
                        UpdateFiles(e.Files);
                    }

                    // Text dragged from another application (systems that tell it only at the drop, like SDL).
                    if (!_local && e.Text is { Length: > 0 } text)
                    {
                        _data.SetData(DataFormats.UnicodeText, text, autoConvert: true);
                    }

                    try
                    {
                        _lastTarget = null;
                        DependencyObject target = GetCurrentTarget(client, out Point point);
                        bool hasData = _local || GetFiles(_data).Length > 0 || e.Text is { Length: > 0 } || e.Content is { IsEmpty: false };
                        return target is not null && hasData ? Raise(DragDrop.DropEvent, keys, target, point) : DragDropEffects.None;
                    }
                    finally
                    {
                        _data = null;
                    }
                }

                default:
                    return DragDropEffects.None;
            }
        }

        // The data of a drag: the application's own data object when it started the drag, else the files and text the
        // system tells.
        private DataObject CreateData(in FileDropEvent e)
        {
            if (PlatformDragSource.Current is { } local)
            {
                _local = true;
                _allowed = local.AllowedEffects;
                return local.Data;
            }

            _local = false;
            _allowed = e.AllowedEffects != global::WpfNt.Platform.Windowing.PlatformDragEffects.None ? (DragDropEffects)(int)e.AllowedEffects : DragDropEffects.None;
            if (e.Content is { IsEmpty: false } content && PlatformClipboard.FromContent(content) is DataObject full)
            {
                // Systems that read the dragged data whole (OLE): every shared format, and the named ones.
                if (e.Files is { Count: > 0 } || content.Files is { Count: > 0 })
                {
                    SetFiles(full, e.Files is { Count: > 0 } ? e.Files : content.Files);
                }

                return full;
            }

            DataObject data = CreateData(e.Files);
            if (e.Text is { Length: > 0 } text)
            {
                // Systems that tell the text while dragging (XDND): elements see it in DragOver.
                data.SetData(DataFormats.UnicodeText, text, autoConvert: true);
            }

            return data;
        }

        private void Leave(DragDropKeyStates keys)
        {
            if (_lastTarget is { } last)
            {
                _lastTarget = null;
                Raise(DragDrop.DragLeaveEvent, keys, last, _source.IsDisposed || _source.RootVisual is null ? default : ToTarget(_lastClient, last));
            }
        }

        private static DataObject CreateData(IReadOnlyList<string> files)
        {
            var data = new DataObject();
            SetFiles(data, files);
            return data;
        }

        private void UpdateFiles(IReadOnlyList<string> files)
        {
            if (!_local && files is { Count: > 0 } && !files.SequenceEqual(GetFiles(_data)))
            {
                SetFiles(_data, files);
            }
        }

        private static void SetFiles(DataObject data, IReadOnlyList<string> files)
        {
            string[] paths = files?.ToArray() ?? Array.Empty<string>();
            data.SetData(DataFormats.FileDrop, paths, autoConvert: false);
            if (paths.Length > 0)
            {
                // OLE's CF_HDROP also offers the first file name, as the shell does.
                data.SetData("FileNameW", new[] { paths[0] }, autoConvert: false);
                data.SetData("FileName", new[] { paths[0] }, autoConvert: false);
            }
        }

        private static string[] GetFiles(DataObject data) => data?.GetData(DataFormats.FileDrop, autoConvert: false) as string[] ?? Array.Empty<string>();

        private static DragDropKeyStates KeyStates(KeyModifiers modifiers, bool buttonDown)
        {
            DragDropKeyStates keys = buttonDown ? DragDropKeyStates.LeftMouseButton : DragDropKeyStates.None;
            if ((modifiers & KeyModifiers.Shift) != 0)
            {
                keys |= DragDropKeyStates.ShiftKey;
            }

            if ((modifiers & KeyModifiers.Control) != 0)
            {
                keys |= DragDropKeyStates.ControlKey;
            }

            if ((modifiers & KeyModifiers.Alt) != 0)
            {
                keys |= DragDropKeyStates.AltKey;
            }

            return keys;
        }

        /// <summary>The element under a client point (device pixels) that allows drops, and the point in its coordinates.</summary>
        private DependencyObject GetCurrentTarget(Point client, out Point targetPoint)
        {
            targetPoint = client;
            if (_source.IsDisposed || _source.RootVisual is null)
            {
                return null;
            }

            // A window disabled by a modal dialog accepts no drops (Win32 does not deliver them to a disabled window).
            if (_source is PlatformPresentationSource { IsInputEnabled: false })
            {
                return null;
            }

            DependencyObject target = MouseDevice.LocalHitTest(client, _source) as DependencyObject;
            target = target switch
            {
                UIElement { AllowDrop: true } element => element,
                ContentElement { AllowDrop: true } content => content,
                UIElement3D { AllowDrop: true } element3D => element3D,
                _ => null,
            };
            if (target is not null)
            {
                targetPoint = ToTarget(client, target);
            }

            return target;
        }

        /// <summary>A client point (device pixels) in the coordinates of an element.</summary>
        private Point ToTarget(Point client, DependencyObject target) =>
            InputElement.TranslatePoint(PointUtil.ClientToRoot(client, _source), _source.RootVisual, target);

        /// <summary>Raises the preview and then the bubbling drag event (OleDropTarget.RaiseDragEvent); returns the effect.</summary>
        private DragDropEffects Raise(RoutedEvent dragEvent, DragDropKeyStates keys, DependencyObject target, Point point)
        {
            DragDropEffects allowed = _allowed != DragDropEffects.None ? _allowed
                : _data is not null && _data.GetDataPresent(DataFormats.UnicodeText, autoConvert: false) && GetFiles(_data).Length == 0 ? TextEffects : FileEffects;
            var args = new DragEventArgs(_data, keys, allowed, target, point)
            {
                RoutedEvent = dragEvent == DragDrop.DragEnterEvent ? DragDrop.PreviewDragEnterEvent
                    : dragEvent == DragDrop.DragOverEvent ? DragDrop.PreviewDragOverEvent
                    : dragEvent == DragDrop.DragLeaveEvent ? DragDrop.PreviewDragLeaveEvent
                    : DragDrop.PreviewDropEvent,
            };
            RaiseOn(target, args);
            if (!args.Handled)
            {
                args.RoutedEvent = dragEvent;
                RaiseOn(target, args);
            }

            if (!args.Handled && (dragEvent == DragDrop.DragEnterEvent || dragEvent == DragDrop.DragOverEvent))
            {
                // OleDropTarget.OnDefaultDragEnter/Over: the allowed effect (copy with Ctrl).
                args.Effects = (args.AllowedEffects & DragDropEffects.Move) != 0 ? DragDropEffects.Move : args.Effects;
                if ((keys & DragDropKeyStates.ControlKey) != 0)
                {
                    args.Effects = DragDropEffects.Copy;
                }
            }

            return args.Effects & allowed;
        }

        private static void RaiseOn(DependencyObject target, DragEventArgs args)
        {
            switch (target)
            {
                case UIElement element:
                    element.RaiseEvent(args);
                    break;
                case ContentElement content:
                    content.RaiseEvent(args);
                    break;
                case UIElement3D element3D:
                    element3D.RaiseEvent(args);
                    break;
            }
        }
    }
}
