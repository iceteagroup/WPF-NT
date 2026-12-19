// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Microsoft.Web.WebView2.Core;

/// <summary>A request of a web resource.</summary>
public class CoreWebView2WebResourceRequest
{
    internal CoreWebView2WebResourceRequest(string uri, string method, Stream? content, string headers)
    {
        Uri = uri;
        Method = method;
        Content = content;
        Headers = new CoreWebView2HttpRequestHeaders(HttpHeaders.Parse(headers));
    }

    internal CoreWebView2WebResourceRequest(string uri, string method, Stream? content, List<KeyValuePair<string, string>> headers)
    {
        Uri = uri;
        Method = method;
        Content = content;
        Headers = new CoreWebView2HttpRequestHeaders(headers);
    }

    /// <summary>Gets or sets the URI.</summary>
    public string Uri { get; set; }

    /// <summary>Gets or sets the HTTP method.</summary>
    public string Method { get; set; }

    /// <summary>Gets or sets the body, or null.</summary>
    public Stream? Content { get; set; }

    /// <summary>Gets the headers.</summary>
    public CoreWebView2HttpRequestHeaders Headers { get; }
}

/// <summary>A response to a web resource request.</summary>
public class CoreWebView2WebResourceResponse
{
    internal CoreWebView2WebResourceResponse(Stream? content, int statusCode, string reasonPhrase, string headers)
    {
        Content = content;
        StatusCode = statusCode;
        ReasonPhrase = reasonPhrase;
        Headers = new CoreWebView2HttpResponseHeaders(HttpHeaders.Parse(headers));
    }

    /// <summary>Gets or sets the body.</summary>
    public Stream? Content { get; set; }

    /// <summary>Gets the headers.</summary>
    public CoreWebView2HttpResponseHeaders Headers { get; }

    /// <summary>Gets or sets the HTTP status code.</summary>
    public int StatusCode { get; set; }

    /// <summary>Gets or sets the reason phrase.</summary>
    public string ReasonPhrase { get; set; }

    /// <summary>Reads the body (from its current position, or from the start of a seekable stream).</summary>
    internal byte[] ReadContent()
    {
        if (Content is null)
        {
            return Array.Empty<byte>();
        }

        if (Content is MemoryStream memory && memory.TryGetBuffer(out ArraySegment<byte> segment))
        {
            return segment.AsSpan((int)memory.Position).ToArray();
        }

        if (Content.CanSeek && Content.Position == Content.Length)
        {
            Content.Position = 0;
        }

        using var copy = new MemoryStream();
        Content.CopyTo(copy);
        return copy.ToArray();
    }
}

/// <summary>A web resource is requested (for the filters added with <see cref="CoreWebView2.AddWebResourceRequestedFilter(string, CoreWebView2WebResourceContext)"/>).</summary>
public class CoreWebView2WebResourceRequestedEventArgs : EventArgs
{
    internal readonly DeferralState Deferrals = new();

    internal CoreWebView2WebResourceRequestedEventArgs(CoreWebView2WebResourceRequest request, CoreWebView2WebResourceContext context, CoreWebView2WebResourceRequestSourceKinds sourceKind)
    {
        Request = request;
        ResourceContext = context;
        RequestedSourceKind = sourceKind;
    }

    /// <summary>Gets the request.</summary>
    public CoreWebView2WebResourceRequest Request { get; }

    /// <summary>Gets or sets the response; null lets the request go on unanswered (it fails for custom schemes).</summary>
    public CoreWebView2WebResourceResponse? Response { get; set; }

    /// <summary>Gets the kind of resource (derived from the request: the main document, else the URI's extension).</summary>
    public CoreWebView2WebResourceContext ResourceContext { get; }

    /// <summary>Gets where the request comes from.</summary>
    public CoreWebView2WebResourceRequestSourceKinds RequestedSourceKind { get; }

    /// <summary>Takes a deferral: the request waits until it completes.</summary>
    public CoreWebView2Deferral GetDeferral() => Deferrals.Get();
}

/// <summary>HTTP request headers.</summary>
public class CoreWebView2HttpRequestHeaders : IEnumerable<KeyValuePair<string, string>>
{
    private readonly List<KeyValuePair<string, string>> _headers;

    internal CoreWebView2HttpRequestHeaders(List<KeyValuePair<string, string>> headers) => _headers = headers;

    internal List<KeyValuePair<string, string>> List => _headers;

    /// <summary>Gets the first value of a header.</summary>
    public string GetHeader(string name)
        => HttpHeaders.Find(_headers, name) ?? throw new ArgumentException($"The header '{name}' is not present.", nameof(name));

    /// <summary>Gets every value of a header.</summary>
    public CoreWebView2HttpHeadersCollectionIterator GetHeaders(string name) => new(_headers.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).ToList());

    /// <summary>Gets whether the header is present.</summary>
    public bool Contains(string name) => HttpHeaders.Find(_headers, name) is not null;

    /// <summary>Sets a header (replacing its values).</summary>
    public void SetHeader(string name, string value)
    {
        RemoveHeader(name);
        _headers.Add(new KeyValuePair<string, string>(name, value));
    }

    /// <summary>Removes a header.</summary>
    public void RemoveHeader(string name) => _headers.RemoveAll(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Gets an iterator over every header.</summary>
    public CoreWebView2HttpHeadersCollectionIterator GetIterator() => new(_headers.ToList());

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _headers.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>HTTP response headers.</summary>
public class CoreWebView2HttpResponseHeaders : IEnumerable<KeyValuePair<string, string>>
{
    private readonly List<KeyValuePair<string, string>> _headers;

    internal CoreWebView2HttpResponseHeaders(List<KeyValuePair<string, string>> headers) => _headers = headers;

    internal List<KeyValuePair<string, string>> List => _headers;

    /// <summary>Adds a header value.</summary>
    public void AppendHeader(string name, string value) => _headers.Add(new KeyValuePair<string, string>(name, value));

    /// <summary>Gets whether the header is present.</summary>
    public bool Contains(string name) => HttpHeaders.Find(_headers, name) is not null;

    /// <summary>Gets the first value of a header.</summary>
    public string GetHeader(string name)
        => HttpHeaders.Find(_headers, name) ?? throw new ArgumentException($"The header '{name}' is not present.", nameof(name));

    /// <summary>Gets every value of a header.</summary>
    public CoreWebView2HttpHeadersCollectionIterator GetHeaders(string name) => new(_headers.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).ToList());

    /// <summary>Gets an iterator over every header.</summary>
    public CoreWebView2HttpHeadersCollectionIterator GetIterator() => new(_headers.ToList());

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _headers.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>An iterator over HTTP headers.</summary>
public class CoreWebView2HttpHeadersCollectionIterator : IEnumerable<KeyValuePair<string, string>>
{
    private readonly List<KeyValuePair<string, string>> _headers;
    private int _index;

    internal CoreWebView2HttpHeadersCollectionIterator(List<KeyValuePair<string, string>> headers) => _headers = headers;

    /// <summary>Gets whether <see cref="GetCurrentHeader"/> has a header.</summary>
    public bool HasCurrentHeader => _index < _headers.Count;

    /// <summary>Gets the current header.</summary>
    public void GetCurrentHeader(out string name, out string value)
    {
        (name, value) = _headers[_index];
    }

    /// <summary>Moves to the next header; false at the end.</summary>
    public bool MoveNext()
    {
        _index++;
        return HasCurrentHeader;
    }

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _headers.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Header text helpers.</summary>
internal static class HttpHeaders
{
    /// <summary>Parses "Name: value" lines (CR LF or LF separated).</summary>
    internal static List<KeyValuePair<string, string>> Parse(string headers)
    {
        var list = new List<KeyValuePair<string, string>>();
        foreach (string line in headers.Split('\n'))
        {
            string trimmed = line.TrimEnd('\r');
            int colon = trimmed.IndexOf(':');
            if (colon > 0)
            {
                list.Add(new KeyValuePair<string, string>(trimmed.Substring(0, colon).Trim(), trimmed.Substring(colon + 1).Trim()));
            }
        }

        return list;
    }

    internal static string? Find(List<KeyValuePair<string, string>> headers, string name)
    {
        foreach (KeyValuePair<string, string> header in headers)
        {
            if (string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return header.Value;
            }
        }

        return null;
    }
}
