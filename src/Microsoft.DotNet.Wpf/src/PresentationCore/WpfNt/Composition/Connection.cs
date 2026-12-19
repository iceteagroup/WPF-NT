// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MS.Internal.WpfNt.Interop;

namespace MS.Internal.WpfNt.Composition
{
    /// <summary>
    /// A transport between the UI thread and a partition (milcore's <c>IMilConnection</c>). Asynchronous connections
    /// use the shared composition thread; synchronous ones get their own partition, processed on the caller's thread
    /// when it presents.
    /// </summary>
    internal sealed class Connection : NativeObject
    {
        internal Connection(bool synchronous)
        {
            IsSynchronous = synchronous;
            Partition = synchronous ? Partition.CreateSameThread() : CompositionEngine.AsyncPartition;
        }

        internal bool IsSynchronous { get; }

        internal Partition Partition { get; }
    }
}
