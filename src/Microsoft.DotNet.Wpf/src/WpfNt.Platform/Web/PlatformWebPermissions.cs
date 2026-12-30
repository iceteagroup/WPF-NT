// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;

namespace WpfNt.Platform.Web;

/// <summary>What the engines share for <see cref="IPlatformWebViewClient.OnPermissionRequested"/>.</summary>
internal static class PlatformWebPermissions
{
    /// <summary>The microphone and the camera, which one <c>getUserMedia</c> can ask for.</summary>
    internal static readonly PlatformWebPermission[] MicrophoneAndCamera = { PlatformWebPermission.Microphone, PlatformWebPermission.Camera };

    /// <summary>
    /// Asks the client for each permission of one request, the next one when the last was allowed: the request is
    /// allowed only if all of them are. The client gets the origin of <paramref name="uri"/>.
    /// </summary>
    internal static void Ask(IPlatformWebViewClient client, IReadOnlyList<PlatformWebPermission> permissions, string uri, bool isUserInitiated, Action<bool?> decide)
    {
        string origin = OriginOf(uri);
        Next(0);

        void Next(int index) => client.OnPermissionRequested(permissions[index], origin, isUserInitiated, allow =>
        {
            if (allow == true && index + 1 < permissions.Count)
            {
                Next(index + 1);
            }
            else
            {
                decide(allow);
            }
        });
    }

    /// <summary>The origin of a page's address as WebView2 writes it, <c>https://example.com/</c>; an address without a host stays as it is.</summary>
    internal static string OriginOf(string uri)
        => Uri.TryCreate(uri, UriKind.Absolute, out Uri? page) && page.Host.Length > 0 ? page.GetLeftPart(UriPartial.Authority) + "/" : uri;
}
