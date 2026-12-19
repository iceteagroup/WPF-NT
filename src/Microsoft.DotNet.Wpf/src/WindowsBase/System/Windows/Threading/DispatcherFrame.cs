// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace System.Windows.Threading
{
    /// <summary>
    ///     Representation of Dispatcher frame.
    /// </summary>
    public class DispatcherFrame : DispatcherObject
    {
        static DispatcherFrame()
        {
        }

        /// <summary>
        ///     Constructs a new instance of the DispatcherFrame class.
        /// </summary>
        public DispatcherFrame() : this(true)
        {
        }
        
        /// <summary>
        ///     Constructs a new instance of the DispatcherFrame class.
        /// </summary>
        /// <param name="exitWhenRequested">
        ///     Indicates whether or not this frame will exit when all frames
        ///     are requested to exit.
        ///     <p/>
        ///     Dispatcher frames typically break down into two categories:
        ///     1) Long running, general purpose frames, that exit only when
        ///        told to.  These frames should exit when requested.
        ///     2) Short running, very specific frames that exit themselves
        ///        when an important criteria is met.  These frames may
        ///        consider not exiting when requested in favor of waiting
        ///        for their important criteria to be met.  These frames
        ///        should have a timeout associated with them.
        /// </param>
        public DispatcherFrame(bool exitWhenRequested)
        {
            _exitWhenRequested = exitWhenRequested;
            _continue = true;
        }

        /// <summary>
        ///     Indicates that this dispatcher frame should exit.
        /// </summary>
        public bool Continue
        {
            get
            {
                // This method is free-threaded.
                    
                // First check if this frame wants to continue.
                bool shouldContinue = _continue;
                if(shouldContinue)
                {
                    // This frame wants to continue, so next check if it will
                    // respect the "exit requests" from the dispatcher.
                    if(_exitWhenRequested)
                    {
                        Dispatcher dispatcher = Dispatcher;
                        
                        // This frame is willing to respect the "exit requests" of
                        // the dispatcher, so check them.
                        if(dispatcher._exitAllFrames || dispatcher._hasShutdownStarted)
                        {
                            shouldContinue = false;
                        }
                    }
                }
                
                return shouldContinue;
            }

            set
            {
                // This method is free-threaded.

                _continue = value;

                // WPF NT: a frame awaited with Dispatcher.PushFrameAsync ends here.
                if(!value)
                {
                    CompleteExit();
                }

                // Post a message so that the message pump will wake up and
                // check our continue state.
                Dispatcher.BeginInvoke(DispatcherPriority.Send, (DispatcherOperationCallback) delegate(object unused) {return null;}, null);
            }
        }

        // WPF NT: Dispatcher.PushFrameAsync. The task completes when the frame ends; no message loop runs for it.
        internal System.Threading.Tasks.Task WhenExited()
        {
            System.Threading.Tasks.Task task;
            lock(_exitLock)
            {
                if(_exited != null)
                {
                    return _exited.Task;
                }

                _exited = new System.Threading.Tasks.TaskCompletionSource<object>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
                task = _exited.Task;
            }

            if(!Continue)
            {
                CompleteExit();
            }
            else
            {
                Dispatcher.AddAsyncFrame(this);
            }

            return task;
        }

        // The dispatcher asked its frames to exit (ExitAllFrames, shutdown).
        internal void ExitIfRequested()
        {
            if(_exitWhenRequested)
            {
                CompleteExit();
            }
        }

        private void CompleteExit()
        {
            System.Threading.Tasks.TaskCompletionSource<object> exited;
            lock(_exitLock)
            {
                exited = _exited;
                _exited = null;
            }

            if(exited != null)
            {
                Dispatcher dispatcher = Dispatcher;
                if(dispatcher.CheckAccess())
                {
                    dispatcher.RemoveAsyncFrame(this);
                }
                else
                {
                    dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => dispatcher.RemoveAsyncFrame(this)));
                }

                exited.TrySetResult(null);
            }
        }

        private readonly object _exitLock = new object();
        private System.Threading.Tasks.TaskCompletionSource<object> _exited;
        private bool _exitWhenRequested;
        private bool _continue;
    }
}
