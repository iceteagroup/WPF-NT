// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.CompilerServices;

// The modern controls' Motion animates WPF NT's internal projection transform (MS.Internal.WpfNt.Media.ProjectionTransform)
// for its 3D flips; their tests check the renderer's bitmap caches.
[assembly: InternalsVisibleTo("WpfNt.Modern, PublicKey=" + MS.Internal.PresentationCore.BuildInfo.WCP_PUBLIC_KEY_STRING)]
[assembly: InternalsVisibleTo("WpfNt.Modern.Tests, PublicKey=" + MS.Internal.PresentationCore.BuildInfo.WCP_PUBLIC_KEY_STRING)]
