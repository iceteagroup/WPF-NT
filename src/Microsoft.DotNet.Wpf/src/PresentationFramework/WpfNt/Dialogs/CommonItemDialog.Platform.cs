// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using MS.Internal.Interop;
using MS.Internal.WpfNt.Dialogs;
using WpfNt.Platform.Dialogs;

namespace Microsoft.Win32
{
    // WPF NT: the file dialogs outside Win32 (docs/PLAN.md, section 7.1): the platform's dialog (IPlatformDialogs), or
    // WPF NT's own drawn by WPF, instead of the shell's IFileDialog.
    public abstract partial class CommonItemDialog
    {
        /// <summary>Opens the chosen file of a save dialog for writing when the platform's location is not a path.</summary>
        private protected Func<Stream> PlatformOpenWrite { get; private set; }

        /// <summary>The file name <see cref="PlatformOpenWrite"/> belongs to.</summary>
        private protected string PlatformOpenWritePath { get; private set; }

        /// <summary>
        /// Shows the platform's dialog. As with the Win32 dialog, the choice goes through WPF's checks (extensions added,
        /// files that must exist, the overwrite prompt) and the <c>FileOk</c>/<c>FolderOk</c> event; when they reject it,
        /// the dialog is shown again with the choice.
        /// </summary>
        private bool RunPlatformDialog(IntPtr hwndOwner)
        {
            PlatformFileDialogRequest request = CreatePlatformRequest(hwndOwner);
            while (true)
            {
                PlatformFileDialogResult result = PlatformDialogHost.ShowFileDialog(request);
                if (result.Status != PlatformDialogStatus.Accepted || result.Paths.Count == 0)
                {
                    return false;
                }

                string[] savedItemNames = _itemNames;
                object revertState = null;
                bool ok = false;
                try
                {
                    _itemNames = result.Paths.ToArray();
                    if (TryHandlePlatformItemOk(result, out revertState))
                    {
                        var cancelArgs = new CancelEventArgs();
                        OnItemOk(cancelArgs);
                        ok = !cancelArgs.Cancel;
                    }
                }
                finally
                {
                    if (!ok)
                    {
                        RevertItemOk(revertState);
                        _itemNames = savedItemNames;
                    }
                }

                if (ok)
                {
                    PlatformOpenWrite = result.OpenWrite;
                    PlatformOpenWritePath = result.OpenWrite is null ? null : CriticalItemName;
                    return true;
                }

                // As the Win32 dialog, which stays open when the choice is rejected: shown again with it.
                request.FileName = result.Paths[0];
                if (result.FilterIndex > 0)
                {
                    request.FilterIndex = result.FilterIndex;
                }
            }
        }

        // --- ShowDialogAsync: the same without nested message loops -----------------------------------------------

        /// <summary>The prompt the checks wanted to show while <see cref="_collectPrompts"/> is on.</summary>
        private (string Message, System.Windows.MessageBoxButton Buttons, System.Windows.MessageBoxImage Image)? _pendingPrompt;

        /// <summary>The questions already answered with Yes (their messages).</summary>
        private System.Collections.Generic.HashSet<string> _confirmedPrompts;

        private bool _collectPrompts;

        /// <summary>
        /// Inside <c>ShowDialogAsync</c> the checks cannot wait for a message box: the prompt is recorded and the
        /// choice rejected; the dialog then asks (awaited) and runs the checks again, which find the answer here.
        /// </summary>
        private bool TryAnswerPromptAsync(string message, System.Windows.MessageBoxButton buttons, System.Windows.MessageBoxImage image, out bool answer)
        {
            answer = false;
            if (!_collectPrompts)
            {
                return false;
            }

            if (_confirmedPrompts is not null && _confirmedPrompts.Contains(message))
            {
                answer = true;
                return true;
            }

            _pendingPrompt ??= (message, buttons, image);
            return true;
        }

        private protected override async System.Threading.Tasks.Task<bool> RunDialogAsync(IntPtr hwndOwner)
        {
            PlatformFileDialogRequest request = CreatePlatformRequest(hwndOwner);
            while (true)
            {
                PlatformFileDialogResult result = await PlatformDialogHost.ShowFileDialogAsync(request);
                if (result.Status != PlatformDialogStatus.Accepted || result.Paths.Count == 0)
                {
                    return false;
                }

                _confirmedPrompts = null;
                while (true)
                {
                    string[] savedItemNames = _itemNames;
                    object revertState = null;
                    bool ok = false;
                    _pendingPrompt = null;
                    _collectPrompts = true;
                    try
                    {
                        _itemNames = result.Paths.ToArray();
                        if (TryHandlePlatformItemOk(result, out revertState))
                        {
                            var cancelArgs = new CancelEventArgs();
                            OnItemOk(cancelArgs);
                            ok = !cancelArgs.Cancel;
                        }
                    }
                    finally
                    {
                        _collectPrompts = false;
                        if (!ok)
                        {
                            RevertItemOk(revertState);
                            _itemNames = savedItemNames;
                        }
                    }

                    if (ok)
                    {
                        PlatformOpenWrite = result.OpenWrite;
                        PlatformOpenWritePath = result.OpenWrite is null ? null : CriticalItemName;
                        return true;
                    }

                    if (_pendingPrompt is not { } prompt)
                    {
                        break;
                    }

                    // The question or message the checks wanted to show: awaited; after a Yes the checks run again.
                    _pendingPrompt = null;
                    System.Windows.MessageBoxResult answer = await System.Windows.MessageBox.ShowCoreAsync(
                        hwndOwner, prompt.Message, PlatformDialogCaption, prompt.Buttons, prompt.Image, System.Windows.MessageBoxResult.OK, 0);
                    if (answer != System.Windows.MessageBoxResult.Yes)
                    {
                        break;
                    }

                    (_confirmedPrompts ??= new System.Collections.Generic.HashSet<string>()).Add(prompt.Message);
                }

                request.FileName = result.Paths[0];
                if (result.FilterIndex > 0)
                {
                    request.FilterIndex = result.FilterIndex;
                }
            }
        }

        /// <summary>The title of the dialog's message boxes (file not found, replace): its title, or the default one.</summary>
        private string PlatformDialogCaption =>
            !string.IsNullOrEmpty(Title) ? Title : this is SaveFileDialog ? "Save As" : this is OpenFolderDialog ? "Select Folder" : "Open";

        /// <summary>The platform request for this dialog's properties.</summary>
        internal PlatformFileDialogRequest CreatePlatformRequest(IntPtr hwndOwner)
        {
            var request = new PlatformFileDialogRequest
            {
                Kind = this is OpenFolderDialog ? PlatformFileDialogKind.Folder : this is SaveFileDialog ? PlatformFileDialogKind.Save : PlatformFileDialogKind.Open,
                Owner = PlatformDialogHost.WindowFromHandle(hwndOwner),
                Title = Title,
                InitialDirectory = !string.IsNullOrEmpty(InitialDirectory) ? InitialDirectory : DefaultDirectory,
                FileName = CriticalItemName,
                Multiselect = GetOption(FOS.ALLOWMULTISELECT),
                ShowHiddenItems = GetOption(FOS.FORCESHOWHIDDEN),
            };

            if (this is FileDialog fileDialog)
            {
                request.Filters = PlatformFileFilter.Parse(fileDialog.Filter);
                request.FilterIndex = fileDialog.FilterIndex;
                request.DefaultExtension = fileDialog.DefaultExt;
            }

            if (this is SaveFileDialog saveFileDialog)
            {
                request.OverwritePrompt = saveFileDialog.OverwritePrompt;
            }

            return request;
        }

        /// <summary>
        /// Checks the choice of a platform dialog (what <c>TryHandleItemOk</c> does with an <c>IFileDialog</c>); the
        /// state returned is reverted by <c>RevertItemOk</c> when the choice is rejected.
        /// </summary>
        private protected virtual bool TryHandlePlatformItemOk(PlatformFileDialogResult result, out object revertState)
        {
            revertState = null;
            return true;
        }
    }

    public abstract partial class FileDialog
    {
        private protected override bool TryHandlePlatformItemOk(PlatformFileDialogResult result, out object revertState)
        {
            revertState = _filterIndex;
            if (result.FilterIndex > 0)
            {
                _filterIndex = result.FilterIndex;
            }

            // The platform asked before replacing the file: WPF does not ask again.
            SaveFileDialog save = result.OverwriteConfirmed ? this as SaveFileDialog : null;
            bool overwritePrompt = save?.OverwritePrompt ?? false;
            if (save is not null)
            {
                save.OverwritePrompt = false;
            }

            try
            {
                return ProcessFileNames();
            }
            finally
            {
                if (save is not null)
                {
                    save.OverwritePrompt = overwritePrompt;
                }
            }
        }
    }
}
