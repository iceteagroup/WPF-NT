// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WpfNt.Platform.Web;

namespace Microsoft.Web.WebView2.Core;

/// <summary>A cookie.</summary>
public class CoreWebView2Cookie
{
    internal CoreWebView2Cookie(PlatformWebCookie cookie) => Platform = cookie;

    internal PlatformWebCookie Platform { get; }

    /// <summary>Gets the name.</summary>
    public string Name => Platform.Name;

    /// <summary>Gets or sets the value.</summary>
    public string Value
    {
        get => Platform.Value;
        set => Platform.Value = value ?? "";
    }

    /// <summary>Gets the domain.</summary>
    public string Domain => Platform.Domain;

    /// <summary>Gets the path.</summary>
    public string Path => Platform.Path;

    /// <summary>Gets or sets the expiry (local time; <see cref="DateTime.MinValue"/> for a session cookie).</summary>
    public DateTime Expires
    {
        get => Platform.Expires is DateTime expires ? expires.ToLocalTime() : DateTime.MinValue;
        set => Platform.Expires = value == DateTime.MinValue ? null : value.ToUniversalTime();
    }

    /// <summary>Gets or sets whether scripts cannot read the cookie.</summary>
    public bool IsHttpOnly
    {
        get => Platform.HttpOnly;
        set => Platform.HttpOnly = value;
    }

    /// <summary>Gets or sets the SameSite policy.</summary>
    public CoreWebView2CookieSameSiteKind SameSite
    {
        get => (CoreWebView2CookieSameSiteKind)Platform.SameSite;
        set => Platform.SameSite = (int)value;
    }

    /// <summary>Gets or sets whether the cookie is sent over secure connections only.</summary>
    public bool IsSecure
    {
        get => Platform.Secure;
        set => Platform.Secure = value;
    }

    /// <summary>Gets whether it is a session cookie.</summary>
    public bool IsSession => Platform.Expires is null;

    /// <summary>Converts the cookie to a <see cref="System.Net.Cookie"/>.</summary>
    public System.Net.Cookie ToSystemNetCookie() => new(Name, Value, Path, Domain)
    {
        HttpOnly = IsHttpOnly,
        Secure = IsSecure,
        Expires = Platform.Expires?.ToLocalTime() ?? DateTime.MinValue,
    };
}

/// <summary>The cookies of a web view's profile.</summary>
public class CoreWebView2CookieManager
{
    private readonly IPlatformWebContext _context;

    internal CoreWebView2CookieManager(IPlatformWebContext context) => _context = context;

    /// <summary>Creates a cookie (not added until <see cref="AddOrUpdateCookie"/>).</summary>
    public CoreWebView2Cookie CreateCookie(string name, string value, string Domain, string Path)
    {
        if (string.IsNullOrEmpty(name))
        {
            throw new ArgumentException("The cookie name is empty.", nameof(name));
        }

        return new CoreWebView2Cookie(new PlatformWebCookie { Name = name, Value = value ?? "", Domain = Domain ?? "", Path = string.IsNullOrEmpty(Path) ? "/" : Path });
    }

    /// <summary>Copies a cookie.</summary>
    public CoreWebView2Cookie CopyCookie(CoreWebView2Cookie cookieParam)
    {
        PlatformWebCookie c = cookieParam.Platform;
        return new CoreWebView2Cookie(new PlatformWebCookie { Name = c.Name, Value = c.Value, Domain = c.Domain, Path = c.Path, Expires = c.Expires, HttpOnly = c.HttpOnly, Secure = c.Secure, SameSite = c.SameSite });
    }

    /// <summary>Creates a cookie from a <see cref="System.Net.Cookie"/>.</summary>
    public CoreWebView2Cookie CreateCookieWithSystemNetCookie(System.Net.Cookie systemNetCookie)
    {
        CoreWebView2Cookie cookie = CreateCookie(systemNetCookie.Name, systemNetCookie.Value, systemNetCookie.Domain, systemNetCookie.Path);
        cookie.IsHttpOnly = systemNetCookie.HttpOnly;
        cookie.IsSecure = systemNetCookie.Secure;
        if (systemNetCookie.Expires != DateTime.MinValue)
        {
            cookie.Expires = systemNetCookie.Expires;
        }

        return cookie;
    }

    /// <summary>Gets the cookies sent to <paramref name="uri"/> (all cookies when it is empty).</summary>
    public async Task<List<CoreWebView2Cookie>> GetCookiesAsync(string uri)
    {
        IReadOnlyList<PlatformWebCookie> cookies = await _context.GetCookiesAsync(uri).ConfigureAwait(true);
        return cookies.Select(c => new CoreWebView2Cookie(c)).ToList();
    }

    /// <summary>Adds or replaces a cookie.</summary>
    public void AddOrUpdateCookie(CoreWebView2Cookie cookie) => Forget(_context.SetCookieAsync(cookie.Platform));

    /// <summary>Deletes a cookie.</summary>
    public void DeleteCookie(CoreWebView2Cookie cookie) => Forget(_context.DeleteCookieAsync(cookie.Platform));

    /// <summary>Deletes the cookies with a name that are sent to <paramref name="uri"/>.</summary>
    public async void DeleteCookies(string name, string uri)
    {
        foreach (PlatformWebCookie cookie in await _context.GetCookiesAsync(uri).ConfigureAwait(true))
        {
            if (cookie.Name == name)
            {
                await _context.DeleteCookieAsync(cookie).ConfigureAwait(true);
            }
        }
    }

    /// <summary>Deletes the cookies with a name, domain and path.</summary>
    public void DeleteCookiesWithDomainAndPath(string name, string Domain, string Path)
        => Forget(_context.DeleteCookieAsync(new PlatformWebCookie { Name = name, Domain = Domain ?? "", Path = string.IsNullOrEmpty(Path) ? "/" : Path }));

    /// <summary>Deletes every cookie of the profile.</summary>
    public void DeleteAllCookies() => Forget(_context.DeleteAllCookiesAsync());

    private static async void Forget(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.WriteLine("WPF NT WebView2 cookies: " + e.Message);
        }
    }
}
