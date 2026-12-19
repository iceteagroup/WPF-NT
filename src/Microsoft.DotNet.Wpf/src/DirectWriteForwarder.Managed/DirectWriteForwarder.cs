// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// WPF NT's DirectWriteForwarder keeps only what other assemblies use from the C++/CLI original: the public
// TrueTypeSubsetter (ReachFramework, for XPS font subsetting) and the DirectWrite loader called by PresentationCore's
// module initializer. The text interface itself (MS.Internal.Text.TextInterface) is compiled into PresentationCore from
// src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Text/TextInterface.

using System;

namespace MS.Internal
{
    /// <summary>Loads DirectWrite: nothing to load in WPF NT.</summary>
    internal sealed class NativeWPFDLLLoader
    {
        public static void LoadDwrite()
        {
        }
    }

    /// <summary>TrueType font subsetting for XPS.</summary>
    public static unsafe class TrueTypeSubsetter
    {
        /// <summary>Creates a font file with only the given glyphs. Not implemented yet: the font is returned whole.</summary>
        internal static byte[] ComputeSubset(void* fontData, int fileSize, Uri sourceUri, int directoryOffset, ushort[] glyphArray)
        {
            var copy = new byte[fileSize];
            new ReadOnlySpan<byte>(fontData, fileSize).CopyTo(copy);
            return copy;
        }
    }
}
