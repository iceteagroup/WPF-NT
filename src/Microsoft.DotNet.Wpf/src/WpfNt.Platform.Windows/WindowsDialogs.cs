// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Platform.Dialogs;

namespace WpfNt.Platform.Windows;

/// <summary>
/// The system's dialogs on the native Windows backend: user32's <c>MessageBox</c> (as WPF's <c>MessageBox</c> on
/// Win32) and the shell's common item dialogs (<c>IFileOpenDialog</c>, <c>IFileSaveDialog</c>, as WPF's file dialogs),
/// called through their vtables (no built-in COM interop: trimming- and NativeAOT-safe).
/// </summary>
/// <remarks>
/// Both dialogs run their own modal loop on the calling thread, which dispatches the thread's messages: the dispatcher's
/// work and rendering continue while they are open. A thread in the multithreaded apartment (the shell's dialogs need a
/// single-threaded one) shows the file dialog on a thread of its own.
/// </remarks>
public sealed unsafe partial class WindowsDialogs : IPlatformDialogs
{
    private const int ErrorCancelled = unchecked((int)0x800704C7); // HRESULT_FROM_WIN32(ERROR_CANCELLED)
    private const int RpcChangedMode = unchecked((int)0x80010106); // RPC_E_CHANGED_MODE
    private const uint SigdnFileSysPath = 0x80058000;

    private static readonly Guid s_clsidFileOpenDialog = new("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
    private static readonly Guid s_clsidFileSaveDialog = new("C0B4E2F3-BA21-4773-8DBA-335EC946EB8B");
    private static readonly Guid s_iidFileOpenDialog = new("D57C7288-D4AD-4768-BE02-9D969532D960");
    private static readonly Guid s_iidFileSaveDialog = new("84BCCD23-5FDE-4CDB-AEA4-AF64B83D78AB");
    private static readonly Guid s_iidShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    /// <inheritdoc/>
    public Task<PlatformMessageBoxResult> ShowMessageBoxAsync(PlatformMessageBoxRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        int answer = MessageBoxW(request.Owner?.Handle ?? IntPtr.Zero, request.Text, request.Title, MessageBoxStyle(request));
        return Task.FromResult(answer == 0 ? PlatformMessageBoxResult.Unavailable : PlatformMessageBoxResult.Of((PlatformMessageBoxButton)answer));
    }

    /// <summary>The <c>MessageBox</c> style of a request (what WPF's <c>MessageBox.ShowCore</c> passes).</summary>
    internal static uint MessageBoxStyle(PlatformMessageBoxRequest request)
    {
        IReadOnlyList<PlatformMessageBoxButton> buttons = request.GetButtons();
        int defaultIndex = 0;
        for (int i = 0; i < buttons.Count; i++)
        {
            if (buttons[i] == request.EffectiveDefaultButton)
            {
                defaultIndex = i;
            }
        }

        uint style = (uint)request.Buttons | (uint)request.Icon | ((uint)defaultIndex << 8);
        if (request.RightAlign)
        {
            style |= 0x00080000; // MB_RIGHT
        }

        if (request.RightToLeft)
        {
            style |= 0x00100000; // MB_RTLREADING
        }

        // Without an owner the box is modal for the thread's windows (Win32 disables only the owner).
        if (request.Owner is null)
        {
            style |= 0x00002000; // MB_TASKMODAL
        }

        return style;
    }

    /// <inheritdoc/>
    public Task<PlatformFileDialogResult> ShowFileDialogAsync(PlatformFileDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromResult(PlatformFileDialogResult.Unavailable);
        }

        int hr = CoInitializeEx(IntPtr.Zero, 2 /* COINIT_APARTMENTTHREADED */);
        if (hr >= 0)
        {
            try
            {
                return Task.FromResult(ShowFileDialog(request, request.Owner?.Handle ?? IntPtr.Zero));
            }
            finally
            {
                CoUninitialize();
            }
        }

        if (hr != RpcChangedMode)
        {
            return Task.FromResult(PlatformFileDialogResult.Unavailable);
        }

        // A multithreaded apartment: the dialog on a single-threaded thread of its own.
        var completion = new TaskCompletionSource<PlatformFileDialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        IntPtr owner = request.Owner?.Handle ?? IntPtr.Zero;
        var thread = new Thread(() =>
        {
            try
            {
                int initialized = CoInitializeEx(IntPtr.Zero, 2);
                try
                {
                    completion.TrySetResult(ShowFileDialog(request, owner));
                }
                finally
                {
                    if (initialized >= 0)
                    {
                        CoUninitialize();
                    }
                }
            }
            catch (Exception e)
            {
                completion.TrySetException(e);
            }
        })
        { IsBackground = true, Name = "WPF NT file dialog" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    /// <summary>The dialog's options (<c>FILEOPENDIALOGOPTIONS</c>) for a request.</summary>
    internal static uint DialogOptions(PlatformFileDialogRequest request)
    {
        uint options = 0x40 /* FOS_FORCEFILESYSTEM */ | 0x800 /* FOS_PATHMUSTEXIST */ | 0x8 /* FOS_NOCHANGEDIR */;
        switch (request.Kind)
        {
            case PlatformFileDialogKind.Open:
                options |= 0x1000; // FOS_FILEMUSTEXIST
                break;
            case PlatformFileDialogKind.Folder:
                options |= 0x20 | 0x1000; // FOS_PICKFOLDERS | FOS_FILEMUSTEXIST
                break;
            case PlatformFileDialogKind.Save:
                options |= 0x20000000; // FOS_DEFAULTNOMINIMODE
                if (request.OverwritePrompt)
                {
                    options |= 0x2; // FOS_OVERWRITEPROMPT
                }

                break;
        }

        if (request.Multiselect && request.Kind != PlatformFileDialogKind.Save)
        {
            options |= 0x200; // FOS_ALLOWMULTISELECT
        }

        if (request.ShowHiddenItems)
        {
            options |= 0x10000000; // FOS_FORCESHOWHIDDEN
        }

        return options;
    }

    private static PlatformFileDialogResult ShowFileDialog(PlatformFileDialogRequest request, IntPtr owner)
    {
        bool save = request.Kind == PlatformFileDialogKind.Save;
        Guid clsid = save ? s_clsidFileSaveDialog : s_clsidFileOpenDialog;
        Guid iid = save ? s_iidFileSaveDialog : s_iidFileOpenDialog;
        IntPtr dialog;
        if (CoCreateInstance(&clsid, IntPtr.Zero, 1 /* CLSCTX_INPROC_SERVER */, &iid, &dialog) < 0 || dialog == IntPtr.Zero)
        {
            return PlatformFileDialogResult.Unavailable;
        }

        var strings = new List<IntPtr>();
        try
        {
            IntPtr Str(string value)
            {
                IntPtr p = Marshal.StringToCoTaskMemUni(value);
                strings.Add(p);
                return p;
            }

            if (request.Kind != PlatformFileDialogKind.Folder && request.Filters.Count > 0)
            {
                var specs = new FilterSpec[request.Filters.Count];
                for (int i = 0; i < specs.Length; i++)
                {
                    PlatformFileFilter filter = request.Filters[i];
                    specs[i] = new FilterSpec { Name = Str(filter.Name), Spec = Str(filter.Patterns.Count == 0 ? "*.*" : string.Join(';', filter.Patterns)) };
                }

                fixed (FilterSpec* p = specs)
                {
                    Call(dialog, 4, (uint)specs.Length, p); // SetFileTypes
                }

                Call(dialog, 5, (uint)Math.Clamp(request.FilterIndex, 1, specs.Length)); // SetFileTypeIndex (1-based)
            }

            Call(dialog, 9, DialogOptions(request)); // SetOptions
            if (request.Title.Length > 0)
            {
                Call(dialog, 17, Str(request.Title)); // SetTitle
            }

            if (request.DefaultExtension.Length > 0)
            {
                Call(dialog, 22, Str(request.DefaultExtension)); // SetDefaultExtension
            }

            string folder = request.StartDirectory;
            if (folder.Length > 0 && ItemFromPath(folder) is var item && item != IntPtr.Zero)
            {
                Call(dialog, 12, item); // SetFolder
                Release(item);
            }

            string name = request.ProposedName;
            if (name.Length > 0)
            {
                Call(dialog, 15, Str(name)); // SetFileName
            }

            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(dialog, 3))(dialog, owner); // Show
            if (hr == ErrorCancelled)
            {
                return PlatformFileDialogResult.Cancelled;
            }

            if (hr < 0)
            {
                return PlatformFileDialogResult.Unavailable;
            }

            var paths = new List<string>();
            if (save)
            {
                IntPtr result;
                if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(dialog, 20))(dialog, &result) >= 0 && result != IntPtr.Zero) // GetResult
                {
                    AddPath(paths, result);
                    Release(result);
                }
            }
            else
            {
                IntPtr array;
                if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(dialog, 27))(dialog, &array) >= 0 && array != IntPtr.Zero) // GetResults
                {
                    uint count;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Slot(array, 7))(array, &count) >= 0) // GetCount
                    {
                        for (uint i = 0; i < count; i++)
                        {
                            IntPtr shellItem;
                            if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(array, 8))(array, i, &shellItem) >= 0 && shellItem != IntPtr.Zero) // GetItemAt
                            {
                                AddPath(paths, shellItem);
                                Release(shellItem);
                            }
                        }
                    }

                    Release(array);
                }
            }

            uint typeIndex = 0;
            if (request.Kind != PlatformFileDialogKind.Folder && request.Filters.Count > 0)
            {
                ((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Slot(dialog, 6))(dialog, &typeIndex); // GetFileTypeIndex
            }

            return paths.Count == 0
                ? PlatformFileDialogResult.Cancelled
                : PlatformFileDialogResult.Accepted(paths, (int)typeIndex, overwriteConfirmed: save && request.OverwritePrompt);
        }
        finally
        {
            foreach (IntPtr p in strings)
            {
                Marshal.FreeCoTaskMem(p);
            }

            Release(dialog);
        }
    }

    private static void AddPath(List<string> paths, IntPtr shellItem)
    {
        IntPtr name;
        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(shellItem, 5))(shellItem, SigdnFileSysPath, &name) >= 0 && name != IntPtr.Zero) // GetDisplayName
        {
            string? path = Marshal.PtrToStringUni(name);
            Marshal.FreeCoTaskMem(name);
            if (!string.IsNullOrEmpty(path))
            {
                paths.Add(path);
            }
        }
    }

    private static IntPtr ItemFromPath(string path)
    {
        if (!Directory.Exists(path))
        {
            return IntPtr.Zero;
        }

        Guid iid = s_iidShellItem;
        IntPtr item;
        fixed (char* p = Path.GetFullPath(path))
        {
            return SHCreateItemFromParsingName(p, IntPtr.Zero, &iid, &item) >= 0 ? item : IntPtr.Zero;
        }
    }

    private static IntPtr Slot(IntPtr obj, int index) => (*(IntPtr**)obj)[index];

    private static void Call(IntPtr obj, int slot, uint value) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Slot(obj, slot))(obj, value);

    private static void Call(IntPtr obj, int slot, IntPtr value) => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(obj, slot))(obj, value);

    private static void Call(IntPtr obj, int slot, uint count, FilterSpec* specs) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, FilterSpec*, int>)Slot(obj, slot))(obj, count, specs);

    private static void Release(IntPtr obj) => ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(obj, 2))(obj);

    [StructLayout(LayoutKind.Sequential)]
    private struct FilterSpec
    {
        public IntPtr Name;
        public IntPtr Spec;
    }

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(IntPtr owner, string text, string caption, uint type);

    [LibraryImport("ole32.dll", EntryPoint = "CoInitializeEx")]
    private static partial int CoInitializeEx(IntPtr reserved, uint coInit);

    [LibraryImport("ole32.dll", EntryPoint = "CoUninitialize")]
    private static partial void CoUninitialize();

    [LibraryImport("ole32.dll", EntryPoint = "CoCreateInstance")]
    private static partial int CoCreateInstance(Guid* clsid, IntPtr outer, uint context, Guid* iid, IntPtr* result);

    [LibraryImport("shell32.dll", EntryPoint = "SHCreateItemFromParsingName")]
    private static partial int SHCreateItemFromParsingName(char* path, IntPtr bindContext, Guid* iid, IntPtr* item);
}
