// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System;
using System.ComponentModel;

namespace System.Windows.Controls
{

    /// <summary>
    /// Determines when accepted files are uploaded.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Select one of the named values, such as <see cref="DropZoneUploadMode.Auto" />, <see cref="DropZoneUploadMode.Manual" />. The member descriptions define the behavior of each value.
    /// </para>
    /// </remarks>
    public enum DropZoneUploadMode
    {

        /// <summary>
        /// Upload after server validation.
        /// </summary>
        Auto,

        /// <summary>
        /// Wait for Upload().
        /// </summary>
        Manual
    }

    /// <summary>
    /// Immutable metadata identifying one selected file. Names are untrusted display names, never server paths.
    /// </summary>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    zone.FilesAdded += (s, e) => Console.WriteLine(e.File.Name);
    /// ]]>
    /// </code>
    /// </example>
    /// <remarks>
    /// <list type="bullet">
    /// <item>
    /// <term><see cref="Id" /></term><description>
    /// Gets the unique queue identity; duplicate names have distinct identities.
    /// </description>
    /// </item>
    /// <item>
    /// <term><see cref="Name" /></term><description>
    /// Gets the client file name.
    /// </description>
    /// </item>
    /// <item>
    /// <term><see cref="Size" /></term><description>
    /// Gets the file length in bytes.
    /// </description>
    /// </item>
    /// </list>
    /// </remarks>
    public sealed class DropZoneFile
    {

        #region Constructors

        internal DropZoneFile(string id, string name, long size, string fullPath = null) { Id = id; Name = name; Size = size; FullPath = fullPath ?? name; }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the unique queue identity; duplicate names have distinct identities.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// Gets the client file name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the file length in bytes.
        /// </summary>
        public long Size { get; }

        /// <summary>
        /// Gets the full path of the local file (WPF NT: files are dropped or browsed from the file system).
        /// </summary>
        public string FullPath { get; }

        #endregion

    }

    /// <summary>
    /// Describes a queue, click, validation, progress, or completion event for a single file.
    /// </summary>
    /// <remarks>
    /// UploadedFile is available only during UploadCompleted. Read or copy its stream synchronously in that handler.
    /// No file is saved automatically. Removing a queue entry does not delete any copy saved by application code.
    /// </remarks>
    /// <example>
    /// <code>
    /// <![CDATA[
    ///    zone.UploadCompleted += (s, e) => {
    ///        using var copy = new System.IO.MemoryStream();
    ///        e.UploadedFile.InputStream.CopyTo(copy);
    ///    };
    /// ]]>
    /// </code>
    /// </example>
    public class DropZoneFileEventArgs : EventArgs
    {

        #region Constructors

        internal DropZoneFileEventArgs(DropZoneFile file, string message = "", long loaded = 0, HttpPostedFile uploaded = null)
        { File = file; Message = message; Loaded = loaded; UploadedFile = uploaded; }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the affected file metadata.
        /// </summary>
        public DropZoneFile File { get; }

        /// <summary>
        /// Gets the validation or failure message; empty for successful events.
        /// </summary>
        public string Message { get; }

        /// <summary>
        /// Gets uploaded file bytes, excluding multipart overhead, clamped to File.Size.
        /// </summary>
        public long Loaded { get; }

        /// <summary>
        /// Gets the received file only during UploadCompleted; otherwise null.
        /// </summary>
        public HttpPostedFile UploadedFile { get; }

        #endregion

    }
}
