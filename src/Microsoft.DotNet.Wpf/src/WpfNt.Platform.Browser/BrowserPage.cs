// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using WpfNt.Web;

namespace WpfNt.Platform.Browser;

/// <summary>
/// The page the WebAssembly application runs in (<see cref="WpfNt.Web.Browser"/>): the browser's information, scripts
/// run with an indirect <c>eval</c>, the application's <c>localStorage</c>, downloads and links. The same API as the
/// remote backend's page.
/// </summary>
internal sealed class BrowserPage : IPlatformBrowser
{
    /// <inheritdoc/>
    public bool IsTouchUserInterface => BrowserApplication.IsTouchUserInterface;

    public BrowserInfo Info
    {
        get
        {
            using JsonDocument json = JsonDocument.Parse(BrowserInterop.BrowserInfo());
            return BrowserInfo.FromJson(json.RootElement);
        }
    }

    public async Task<string?> EvalAsync(string script)
    {
        string answer = await BrowserInterop.EvalScript(script).ConfigureAwait(false);
        using JsonDocument json = JsonDocument.Parse(answer);
        JsonElement root = json.RootElement;
        if (root.TryGetProperty("ok", out JsonElement ok) && ok.ValueKind == JsonValueKind.True)
        {
            return root.TryGetProperty("v", out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }

        string message = root.TryGetProperty("e", out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() ?? string.Empty : string.Empty;
        throw new BrowserScriptException(message.Length > 0 ? message : "The script failed.");
    }

    public bool Download(string fileName, byte[] data, string contentType)
    {
        BrowserInterop.Download(fileName, data, contentType);
        return true;
    }

    public bool OpenUri(string uri)
    {
        BrowserInterop.OpenUri(uri);
        return true;
    }

    public string? GetStorageItem(string key) => BrowserInterop.StorageGet(key);

    public void SetStorageItem(string key, string? value) => BrowserInterop.StorageSet(key, value);

    public IReadOnlyList<string> StorageKeys
    {
        get
        {
            using JsonDocument json = JsonDocument.Parse(BrowserInterop.StorageKeys());
            return [.. json.RootElement.EnumerateArray().Where(k => k.ValueKind == JsonValueKind.String).Select(k => k.GetString()!)];
        }
    }
}
