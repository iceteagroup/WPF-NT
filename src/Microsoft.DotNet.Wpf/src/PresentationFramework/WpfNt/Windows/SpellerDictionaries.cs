// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.IO;
using System.Security.Cryptography;
using System.Windows.Documents.MsSpellCheckLib;
using System.Windows.Threading;
using MS.Internal;

namespace System.Windows.Documents;

/// <summary>
/// The custom dictionaries of one speller. Windows' spell checker reads a private copy that is registered for the user;
/// all spellers of the process share one copy of a dictionary. The last one that stops using it removes the copy, at the
/// latest when its dispatcher shuts down or the process ends: Windows keeps registrations, and finalizers don't run then.
/// </summary>
internal sealed class SpellerDictionaries
{
    /// <summary>A registered copy, and how often the spellers of the process loaded it.</summary>
    internal sealed class Copy(string key, string path, string languageTag)
    {
        internal string Key { get; } = key;
        internal string Path { get; } = path;
        internal string LanguageTag { get; } = languageTag;
        internal int Uses { get; set; } = 1;
    }

    private static readonly object s_lock = new();
    private static readonly Dictionary<string, Copy> s_copies = [];

    // Tests replace them: only Windows has the spell checker.
    private static Action<string, string> s_register = (path, tag) => SpellCheckerFactory.RegisterUserDictionary(path, tag);
    private static Action<string, string> s_unregister = (path, tag) => SpellCheckerFactory.UnregisterUserDictionary(path, tag);

    private readonly Dispatcher _dispatcher;
    private readonly List<Copy> _loaded = [];

    internal SpellerDictionaries(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    /// <summary>Loads a dictionary; the result is what <see cref="Unload"/> takes.</summary>
    /// <param name="path">The application's dictionary. It can be deleted afterwards.</param>
    /// <param name="languageTag">The language it is for.</param>
    /// <param name="writeCopy">Writes the dictionary to a new file the way Windows reads it.</param>
    internal Copy Load(string path, string languageTag, Action<string, FileStream> writeCopy)
    {
        // By content, not by path: a file that changed is another dictionary, and those from a pack URI get a new
        // temporary file each time. The language is in the content.
        string key;
        using (FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            key = Convert.ToHexString(SHA256.HashData(stream));
        }

        Copy copy;
        lock (s_lock)
        {
            if (s_copies.TryGetValue(key, out copy))
            {
                copy.Uses++;
            }
            else
            {
                string copyPath = null;
                try
                {
                    using (FileStream stream = FileHelper.CreateAndOpenTemporaryFile(out copyPath, extension: "dic"))
                    {
                        writeCopy(path, stream);
                    }

                    s_register(copyPath, languageTag);
                }
                catch
                {
                    FileHelper.DeleteTemporaryFile(copyPath);
                    throw;
                }

                copy = new Copy(key, copyPath, languageTag);
                s_copies.Add(key, copy);
            }
        }

        if (_loaded.Count == 0)
        {
            _dispatcher.ShutdownFinished += OnShutdownFinished;
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        }

        _loaded.Add(copy);
        return copy;
    }

    internal void Unload(Copy copy)
    {
        if (_loaded.Remove(copy))
        {
            StopWatchingWhenEmpty();
            Release(copy);
        }
    }

    internal void Clear()
    {
        Copy[] copies = [.. _loaded];
        _loaded.Clear();
        StopWatchingWhenEmpty();
        foreach (Copy copy in copies)
        {
            try
            {
                Release(copy);
            }
            catch
            {
                // The others should still be removed.
            }
        }
    }

    private static void Release(Copy copy)
    {
        lock (s_lock)
        {
            if (--copy.Uses > 0)
            {
                return;
            }

            s_copies.Remove(copy.Key);
            try
            {
                s_unregister(copy.Path, copy.LanguageTag);
            }
            finally
            {
                FileHelper.DeleteTemporaryFile(copy.Path);
            }
        }
    }

    private void StopWatchingWhenEmpty()
    {
        if (_loaded.Count == 0)
        {
            _dispatcher.ShutdownFinished -= OnShutdownFinished;
            AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        }
    }

    private void OnShutdownFinished(object sender, EventArgs e) => Clear();

    private void OnProcessExit(object sender, EventArgs e)
    {
        // Environment.Exit on the thread of the speller. From another thread the spell checker's COM objects would wait
        // for this one, which may never answer again.
        if (_dispatcher.CheckAccess())
        {
            Clear();
        }
    }
}
