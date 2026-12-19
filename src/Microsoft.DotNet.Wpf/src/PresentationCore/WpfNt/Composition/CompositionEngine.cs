// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// Process-wide state of the managed composition engine (the counterpart of milcore's partition manager).
    /// </summary>
    internal static class CompositionEngine
    {
        internal static object EngineLock { get; } = new();
        internal static object MediaSystemLock { get; } = new();

        private static Partition s_asyncPartition;
        private static int s_initializeCount;

        /// <summary>Gets the partition that serves asynchronous connections (its own thread).</summary>
        internal static Partition AsyncPartition
        {
            get
            {
                lock (EngineLock)
                {
                    return s_asyncPartition ??= Partition.CreateThreaded();
                }
            }
        }

        /// <summary>Gets whether the asynchronous partition has applied and rendered everything submitted to it.</summary>
        internal static bool IsIdle
        {
            get
            {
                Partition partition;
                lock (EngineLock)
                {
                    partition = s_asyncPartition;
                }

                return partition is null || partition.IsIdle;
            }
        }

        internal static void Initialize()
        {
            lock (EngineLock)
            {
                s_initializeCount++;
            }
        }

        internal static void Shutdown()
        {
            Partition partition = null;
            lock (EngineLock)
            {
                if (--s_initializeCount == 0)
                {
                    partition = s_asyncPartition;
                    s_asyncPartition = null;
                }
            }

            partition?.Shutdown();
        }
    }
}
