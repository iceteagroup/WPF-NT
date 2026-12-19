// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.InteropServices;

//
//  ABOUT THIS FILE:
//   -- This file contains native methods which are deemed SAFE for partial trust callers
//   -- These methods DO have the SuppressUnmanagedCodeSecurity attribute which means 
//       stalk walks for unmanaged 
//      code will stop with the immediate caler. 
//   -- Put methods in here which are needed in partial trust scenarios
//   -- If you have questions about how to use this file, email avsee

namespace MS.Win32.PresentationCore
{
    internal static partial class SafeNativeMethods
    {
       internal static int MilCompositionEngine_InitializePartitionManager(int nPriority)
       {
            return SafeNativeMethodsPrivate.MilCompositionEngine_InitializePartitionManager(nPriority);
       }

       internal static int MilCompositionEngine_DeinitializePartitionManager()
       {
            return SafeNativeMethodsPrivate.MilCompositionEngine_DeinitializePartitionManager();
       }

       internal static long GetNextPerfElementId()
       {
           return SafeNativeMethodsPrivate.GetNextPerfElementId();
       }

       private static partial class SafeNativeMethodsPrivate
       {
            // WPF NT: managed replacement of a native entry point.
            internal static int MilCompositionEngine_InitializePartitionManager(int nPriority) => global::MS.Internal.WpfNt.Interop.MilCore.MilCompositionEngine_InitializePartitionManager(nPriority);

            // WPF NT: managed replacement of a native entry point.
            internal static int MilCompositionEngine_DeinitializePartitionManager() => global::MS.Internal.WpfNt.Interop.MilCore.MilCompositionEngine_DeinitializePartitionManager();

            // WPF NT: managed replacement of a native entry point.
            internal static long GetNextPerfElementId() => global::MS.Internal.WpfNt.Interop.MilCore.GetNextPerfElementId();
       }
    }
}

