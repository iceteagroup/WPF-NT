// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace System.Windows.Controls;

/// <summary>
///  A file received by a <see cref="DropZone"/> (<see cref="DropZoneFileEventArgs.UploadedFile"/>). In Wisej.NET this is
///  the file posted by the browser; in WPF NT the "upload" reads the dropped or browsed local file, so the same
///  handler code (<see cref="InputStream"/>, <see cref="SaveAs"/>) works unchanged.
/// </summary>
public sealed class HttpPostedFile
{
    private readonly string _path;
    private FileStream? _stream;

    internal HttpPostedFile(string path, string fileName, long length)
    {
        _path = path;
        FileName = fileName;
        ContentLength = length > int.MaxValue ? int.MaxValue : (int)length;
    }

    /// <summary>Gets the file name.</summary>
    public string FileName { get; }

    /// <summary>Gets the file length in bytes.</summary>
    public int ContentLength { get; }

    /// <summary>Gets the MIME type of the file, from its extension.</summary>
    public string ContentType => Path.GetExtension(FileName).ToLowerInvariant() switch
    {
        ".txt" => "text/plain",
        ".csv" => "text/csv",
        ".htm" or ".html" => "text/html",
        ".json" => "application/json",
        ".xml" => "application/xml",
        ".pdf" => "application/pdf",
        ".zip" => "application/zip",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".svg" => "image/svg+xml",
        ".webp" => "image/webp",
        ".doc" => "application/msword",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xls" => "application/vnd.ms-excel",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        _ => "application/octet-stream",
    };

    /// <summary>Gets a stream with the content of the file (valid during the UploadCompleted handler).</summary>
    public Stream InputStream => _stream ??= new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);

    /// <summary>Saves the content of the file.</summary>
    /// <param name="filename">The path of the copy.</param>
    public void SaveAs(string filename)
    {
        ArgumentNullException.ThrowIfNull(filename);
        File.Copy(_path, filename, overwrite: true);
    }

    internal void Close()
    {
        _stream?.Dispose();
        _stream = null;
    }
}

/// <summary>
///  Provides data for <see cref="DropZone.Browse"/> (WPF NT): the handler shows a file picker of its choice and
///  adds the chosen paths to <see cref="FileNames"/>; the drop zone then validates and queues them like dropped files.
/// </summary>
public class DropZoneBrowseEventArgs : EventArgs
{
    /// <summary>Gets the full paths of the files to add.</summary>
    public IList<string> FileNames { get; } = new List<string>();

    /// <summary>Gets whether more than one file may be chosen (<see cref="DropZone.Multiple"/>).</summary>
    public bool Multiple { get; init; }

    /// <summary>Gets the allowed extensions (<see cref="DropZone.AllowedExtensions"/>), for the picker's filter.</summary>
    public IReadOnlyList<string> AllowedExtensions { get; init; } = [];
}
