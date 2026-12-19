// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace WpfNt.Platform.Dialogs;

/// <summary>
/// The headless platform's dialogs: answers scripted by tests. Each request is recorded (<see cref="MessageBoxes"/>,
/// <see cref="FileDialogs"/>) and answered by the next queued answer, else by the handler, else
/// <see cref="PlatformDialogStatus.Unavailable"/> (WPF NT then shows its own dialog in a headless window, which tests
/// can drive like any window).
/// </summary>
public sealed class HeadlessDialogs : IPlatformDialogs
{
    private readonly ConcurrentQueue<Func<PlatformMessageBoxRequest, Task<PlatformMessageBoxResult>>> _messageBoxAnswers = new();
    private readonly ConcurrentQueue<Func<PlatformFileDialogRequest, Task<PlatformFileDialogResult>>> _fileDialogAnswers = new();

    /// <summary>Gets the message boxes shown, oldest first.</summary>
    public List<PlatformMessageBoxRequest> MessageBoxes { get; } = new();

    /// <summary>Gets the file dialogs shown, oldest first.</summary>
    public List<PlatformFileDialogRequest> FileDialogs { get; } = new();

    /// <summary>Gets or sets the answer of message boxes without a queued answer, or null (Unavailable).</summary>
    public Func<PlatformMessageBoxRequest, PlatformMessageBoxResult>? MessageBoxHandler { get; set; }

    /// <summary>Gets or sets the answer of file dialogs without a queued answer, or null (Unavailable).</summary>
    public Func<PlatformFileDialogRequest, PlatformFileDialogResult>? FileDialogHandler { get; set; }

    /// <summary>Queues the button the next message box answers.</summary>
    public void EnqueueMessageBox(PlatformMessageBoxButton button) => _messageBoxAnswers.Enqueue(_ => Task.FromResult(PlatformMessageBoxResult.Of(button)));

    /// <summary>
    /// Queues an answer of the next message box given later: the task completes when the test chooses (a dialog the
    /// user answers while the dispatcher keeps running).
    /// </summary>
    public void EnqueueMessageBox(Func<PlatformMessageBoxRequest, Task<PlatformMessageBoxResult>> answer) => _messageBoxAnswers.Enqueue(answer);

    /// <summary>Queues the answer of the next file dialog.</summary>
    public void EnqueueFileDialog(PlatformFileDialogResult result) => _fileDialogAnswers.Enqueue(_ => Task.FromResult(result));

    /// <summary>Queues an answer of the next file dialog given later.</summary>
    public void EnqueueFileDialog(Func<PlatformFileDialogRequest, Task<PlatformFileDialogResult>> answer) => _fileDialogAnswers.Enqueue(answer);

    /// <inheritdoc/>
    public Task<PlatformMessageBoxResult> ShowMessageBoxAsync(PlatformMessageBoxRequest request)
    {
        lock (MessageBoxes)
        {
            MessageBoxes.Add(request);
        }

        if (_messageBoxAnswers.TryDequeue(out Func<PlatformMessageBoxRequest, Task<PlatformMessageBoxResult>>? answer))
        {
            return answer(request);
        }

        return Task.FromResult(MessageBoxHandler?.Invoke(request) ?? PlatformMessageBoxResult.Unavailable);
    }

    /// <inheritdoc/>
    public Task<PlatformFileDialogResult> ShowFileDialogAsync(PlatformFileDialogRequest request)
    {
        lock (FileDialogs)
        {
            FileDialogs.Add(request);
        }

        if (_fileDialogAnswers.TryDequeue(out Func<PlatformFileDialogRequest, Task<PlatformFileDialogResult>>? answer))
        {
            return answer(request);
        }

        return Task.FromResult(FileDialogHandler?.Invoke(request) ?? PlatformFileDialogResult.Unavailable);
    }

    /// <summary>Forgets the requests and the queued answers, and removes the handlers.</summary>
    public void Reset()
    {
        lock (MessageBoxes)
        {
            MessageBoxes.Clear();
        }

        lock (FileDialogs)
        {
            FileDialogs.Clear();
        }

        _messageBoxAnswers.Clear();
        _fileDialogAnswers.Clear();
        MessageBoxHandler = null;
        FileDialogHandler = null;
    }
}
