// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace System.Windows.Controls;

/// <summary>The layout of a <see cref="MediaPlayerView"/>.</summary>
public enum MediaPlayerViewMode
{
    /// <summary>
    /// The video layout, or the compact audio layout when the media has no video (<see cref="MediaElement.HasVideo"/>
    /// false once opened; before that, a source with an audio file extension).
    /// </summary>
    Auto,

    /// <summary>The video layout: the video with the transport controls over it.</summary>
    Video,

    /// <summary>The compact audio layout: artwork, title and artist, and the transport controls.</summary>
    Audio,
}

/// <summary>The playback state of a <see cref="MediaPlayerView"/>.</summary>
public enum MediaPlayerViewState
{
    /// <summary>No source.</summary>
    Closed,

    /// <summary>The source is being opened.</summary>
    Loading,

    /// <summary>Opened and paused (or stopped).</summary>
    Paused,

    /// <summary>Playing.</summary>
    Playing,

    /// <summary>Played to the end.</summary>
    Ended,

    /// <summary>The media could not be opened or played (<see cref="MediaPlayerView.ErrorMessage"/> says why).</summary>
    Failed,
}
