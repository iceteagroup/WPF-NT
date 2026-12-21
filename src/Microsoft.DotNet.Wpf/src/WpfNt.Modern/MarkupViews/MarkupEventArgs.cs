// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.Windows.Media;

namespace System.Windows.Controls
{

    /// <summary>
    /// The link that was clicked (<see cref="MarkupControl.LinkClick"/>). Nothing opens it: the application decides.
    /// </summary>
    public class MarkupLinkEventArgs : EventArgs
    {
        /// <summary>Initializes the event data.</summary>
        /// <param name="url">The address, as written in the text.</param>
        /// <param name="title">The title, or null.</param>
        /// <param name="text">The text of the link.</param>
        public MarkupLinkEventArgs(string url, string title, string text)
        {
            Url = url;
            Title = title;
            Text = text;
        }

        /// <summary>Gets the address, as written in the text. A text from others can contain any address: check it before opening it.</summary>
        public string Url { get; }

        /// <summary>Gets the title of the link, or null.</summary>
        public string Title { get; }

        /// <summary>Gets the text of the link.</summary>
        public string Text { get; }
    }

    /// <summary>
    /// An image a text asks for (<see cref="MarkupControl.ImageLoading"/>). The control never loads one itself: set
    /// <see cref="Image"/>, or call <see cref="MarkupControl.SetImage"/> later. Until then its alternative text is shown.
    /// </summary>
    public class MarkupImageEventArgs : EventArgs
    {
        /// <summary>Initializes the event data.</summary>
        /// <param name="source">The source, as written in the text.</param>
        public MarkupImageEventArgs(string source) => Source = source;

        /// <summary>Gets the source, as written in the text. A text from others can contain any source: check it before loading it.</summary>
        public string Source { get; }

        /// <summary>Gets or sets the image. It is shown with one device independent unit per pixel, or in the size the text gives it.</summary>
        public ImageSource Image { get; set; }
    }
}
