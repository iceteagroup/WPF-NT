// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using WpfNt.Platform.Dialogs;
using WpfNt.Platform.MacOS.Native;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// The system's dialogs on the native macOS backend: <c>NSAlert</c> for message boxes, <c>NSOpenPanel</c> and
/// <c>NSSavePanel</c> for the file dialogs. With an owner window they are sheets on it
/// (<c>beginSheetModalForWindow:completionHandler:</c>), without one the panels are shown with
/// <c>beginWithCompletionHandler:</c>: both return at once, and WPF's nested dispatcher frame keeps pumping AppKit's
/// events (the sheet's included) and rendering until the completion handler runs. An alert without an owner runs
/// <c>runModal</c> (AppKit's modal loop: WPF's windows do not render until it closes).
/// </summary>
/// <remarks>
/// Completion handlers are Objective-C blocks: a global block literal (no copy or dispose helpers) whose invoke function
/// is an <c>UnmanagedCallersOnly</c> method finding its task through a <see cref="GCHandle"/>.
/// </remarks>
internal sealed unsafe class MacDialogs : IPlatformDialogs
{
    private const nint AlertFirstButtonReturn = 1000;
    private const nint ModalResponseOK = 1;

    private static nint s_globalBlockClass;
    private static BlockDescriptor* s_descriptor;

    /// <inheritdoc/>
    public Task<PlatformMessageBoxResult> ShowMessageBoxAsync(PlatformMessageBoxRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ObjC.EnsureLoaded() is not null || !MacPlatform.IsMainThread)
        {
            return Task.FromResult(PlatformMessageBoxResult.Unavailable);
        }

        nint pool = ObjC.PoolPush();
        try
        {
            nint alert = ObjC.Autorelease(ObjC.New("NSAlert"));
            if (request.Title.Length > 0)
            {
                ObjC.Send(alert, "setMessageText:", ObjC.NSString(request.Title));
                ObjC.Send(alert, "setInformativeText:", ObjC.NSString(request.Text));
            }
            else
            {
                ObjC.Send(alert, "setMessageText:", ObjC.NSString(request.Text));
            }

            // NSAlertStyleWarning 0, Informational 1, Critical 2.
            ObjC.Send(alert, "setAlertStyle:", request.Icon switch
            {
                PlatformMessageBoxIcon.Error => 2,
                PlatformMessageBoxIcon.Warning => 0,
                _ => 1,
            });

            // The first button is the default (Return, the rightmost); AppKit gives Escape to a button named Cancel.
            List<PlatformMessageBoxButton> order = AlertButtonOrder(request);
            foreach (PlatformMessageBoxButton button in order)
            {
                nint added = ObjC.Send(alert, "addButtonWithTitle:", ObjC.NSString(PlatformMessageBoxRequest.LabelOf(button)));
                if (button == request.CancelButton && button != PlatformMessageBoxButton.Cancel && button != order[0])
                {
                    ObjC.Send(added, "setKeyEquivalent:", ObjC.NSString("\u001b"));
                }
            }

            PlatformMessageBoxResult ToResult(nint response)
            {
                nint index = response - AlertFirstButtonReturn;
                return index >= 0 && index < order.Count ? PlatformMessageBoxResult.Of(order[(int)index]) : PlatformMessageBoxResult.Of(request.CancelButton);
            }

            if (OwnerWindow(request.Owner) is var owner && owner != 0)
            {
                var completion = new TaskCompletionSource<PlatformMessageBoxResult>();
                ObjC.Send(alert, "beginSheetModalForWindow:completionHandler:", owner, CompletionBlock(response => completion.TrySetResult(ToResult(response))));
                return completion.Task;
            }

            return Task.FromResult(ToResult(ObjC.Send(alert, "runModal")));
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    /// <summary>The buttons in the order they are added to the alert: the default first, then the others in WPF's order.</summary>
    internal static List<PlatformMessageBoxButton> AlertButtonOrder(PlatformMessageBoxRequest request)
    {
        PlatformMessageBoxButton first = request.EffectiveDefaultButton;
        var order = new List<PlatformMessageBoxButton> { first };
        foreach (PlatformMessageBoxButton button in request.GetButtons())
        {
            if (button != first)
            {
                order.Add(button);
            }
        }

        return order;
    }

    /// <inheritdoc/>
    public Task<PlatformFileDialogResult> ShowFileDialogAsync(PlatformFileDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ObjC.EnsureLoaded() is not null || !MacPlatform.IsMainThread)
        {
            return Task.FromResult(PlatformFileDialogResult.Unavailable);
        }

        nint pool = ObjC.PoolPush();
        try
        {
            bool save = request.Kind == PlatformFileDialogKind.Save;
            nint panel = ObjC.Retain(ObjC.Send(ObjC.Class(save ? "NSSavePanel" : "NSOpenPanel"), save ? "savePanel" : "openPanel"));
            if (request.Title.Length > 0)
            {
                ObjC.Send(panel, "setTitle:", ObjC.NSString(request.Title));
                ObjC.Send(panel, "setMessage:", ObjC.NSString(request.Title));
            }

            ObjC.SendFlag(panel, "setShowsHiddenFiles:", request.ShowHiddenItems);
            ObjC.SendFlag(panel, "setCanCreateDirectories:", true);
            if (!save)
            {
                bool folder = request.Kind == PlatformFileDialogKind.Folder;
                ObjC.SendFlag(panel, "setCanChooseFiles:", !folder);
                ObjC.SendFlag(panel, "setCanChooseDirectories:", folder);
                ObjC.SendFlag(panel, "setAllowsMultipleSelection:", request.Multiselect);
                ObjC.SendFlag(panel, "setResolvesAliases:", true);
            }
            else
            {
                ObjC.SendFlag(panel, "setExtensionHidden:", false);
                if (request.ProposedName.Length > 0)
                {
                    ObjC.Send(panel, "setNameFieldStringValue:", ObjC.NSString(request.ProposedName));
                }
            }

            // The filter selected first: its extensions (macOS panels have no file type list of their own).
            if (request.Kind != PlatformFileDialogKind.Folder && request.InitialFilter is { MatchesAll: false } filter && filter.Extensions.Count > 0)
            {
                nint types = ObjC.Send(ObjC.Class("NSMutableArray"), "array");
                foreach (string extension in filter.Extensions)
                {
                    ObjC.Send(types, "addObject:", ObjC.NSString(extension));
                }

                ObjC.Send(panel, "setAllowedFileTypes:", types);
                ObjC.SendFlag(panel, "setAllowsOtherFileTypes:", save);
            }

            string start = request.StartDirectory;
            if (start.Length > 0 && Directory.Exists(start))
            {
                nint url = ObjC.SendFlag(ObjC.Class("NSURL"), "fileURLWithPath:isDirectory:", ObjC.NSString(Path.GetFullPath(start)), true);
                ObjC.Send(panel, "setDirectoryURL:", url);
            }

            var completion = new TaskCompletionSource<PlatformFileDialogResult>();
            nint block = CompletionBlock(response =>
            {
                try
                {
                    completion.TrySetResult(response == ModalResponseOK ? Results(panel, request) : PlatformFileDialogResult.Cancelled);
                }
                finally
                {
                    ObjC.Release(panel);
                }
            });

            nint owner = OwnerWindow(request.Owner);
            if (owner != 0)
            {
                ObjC.Send(panel, "beginSheetModalForWindow:completionHandler:", owner, block);
            }
            else
            {
                ObjC.Send(panel, "beginWithCompletionHandler:", block);
            }

            return completion.Task;
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    private static PlatformFileDialogResult Results(nint panel, PlatformFileDialogRequest request)
    {
        var paths = new List<string>();
        if (request.Kind == PlatformFileDialogKind.Save)
        {
            AddPath(paths, ObjC.Send(panel, "URL"));
        }
        else
        {
            nint urls = ObjC.Send(panel, "URLs");
            nint count = ObjC.Send(urls, "count");
            for (nint i = 0; i < count; i++)
            {
                AddPath(paths, ObjC.Send(urls, "objectAtIndex:", i));
            }
        }

        // NSSavePanel asks before replacing a file.
        return paths.Count == 0
            ? PlatformFileDialogResult.Cancelled
            : PlatformFileDialogResult.Accepted(paths, 0, overwriteConfirmed: request.Kind == PlatformFileDialogKind.Save);
    }

    private static void AddPath(List<string> paths, nint url)
    {
        if (url != 0 && ObjC.ToManagedString(ObjC.Send(url, "path")) is { Length: > 0 } path)
        {
            paths.Add(path);
        }
    }

    private static nint OwnerWindow(Windowing.IPlatformWindow? owner) =>
        owner is MacWindow { IsClosed: false } window ? window.NSWindow : 0;

    /// <summary>A completion block <c>^(NSModalResponse)</c> running an action once (main thread).</summary>
    private static nint CompletionBlock(Action<nint> action)
    {
        if (s_globalBlockClass == 0)
        {
            nint system = NativeLibrary.Load("/usr/lib/libSystem.B.dylib");
            s_globalBlockClass = NativeLibrary.GetExport(system, "_NSConcreteGlobalBlock");
            s_descriptor = (BlockDescriptor*)NativeMemory.AllocZeroed((nuint)sizeof(BlockDescriptor));
            s_descriptor->Size = (nuint)sizeof(BlockLiteral);
        }

        // Global blocks are never copied or freed by the runtime; the literal is kept (a few bytes per dialog) since
        // AppKit may still look at it after calling it.
        var block = (BlockLiteral*)NativeMemory.AllocZeroed((nuint)sizeof(BlockLiteral));
        block->Isa = s_globalBlockClass;
        block->Flags = 1 << 28; // BLOCK_IS_GLOBAL
        block->Invoke = (nint)(delegate* unmanaged<BlockLiteral*, nint, void>)&InvokeCompletion;
        block->Descriptor = s_descriptor;
        block->Context = GCHandle.ToIntPtr(GCHandle.Alloc(action));
        return (nint)block;
    }

    [UnmanagedCallersOnly]
    private static void InvokeCompletion(BlockLiteral* block, nint response)
    {
        nint context = block->Context;
        if (context == 0)
        {
            return;
        }

        block->Context = 0;
        GCHandle handle = GCHandle.FromIntPtr(context);
        var action = (Action<nint>)handle.Target!;
        handle.Free();
        if (MacPlatform.Instance is { } platform)
        {
            platform.Guard(() => action(response));
        }
        else
        {
            action(response);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlockDescriptor
    {
        public nuint Reserved;
        public nuint Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlockLiteral
    {
        public nint Isa;
        public int Flags;
        public int Reserved;
        public nint Invoke;
        public BlockDescriptor* Descriptor;
        public nint Context;
    }
}
