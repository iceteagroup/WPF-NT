// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace Microsoft.Win32;

/// <summary>Defines identifiers for the power mode events reported by the operating system.</summary>
public enum PowerModes
{
    /// <summary>The operating system is about to resume from a suspended state.</summary>
    Resume = 1,

    /// <summary>A power mode status notification event has been raised by the operating system.</summary>
    StatusChange = 2,

    /// <summary>The operating system is about to be suspended.</summary>
    Suspend = 3,
}

/// <summary>Defines identifiers that represent how the current logon session is ending.</summary>
public enum SessionEndReasons
{
    /// <summary>The user is logging off and ending the current user session.</summary>
    Logoff = 1,

    /// <summary>The operating system is shutting down.</summary>
    SystemShutdown = 2,
}

/// <summary>Defines identifiers used to represent the type of a session switch event.</summary>
public enum SessionSwitchReason
{
    /// <summary>A session has been connected from the console.</summary>
    ConsoleConnect = 1,

    /// <summary>A session has been disconnected from the console.</summary>
    ConsoleDisconnect = 2,

    /// <summary>A session has been connected from a remote connection.</summary>
    RemoteConnect = 3,

    /// <summary>A session has been disconnected from a remote connection.</summary>
    RemoteDisconnect = 4,

    /// <summary>A user has logged on to a session.</summary>
    SessionLogon = 5,

    /// <summary>A user has logged off from a session.</summary>
    SessionLogoff = 6,

    /// <summary>A session has been locked.</summary>
    SessionLock = 7,

    /// <summary>A session has been unlocked.</summary>
    SessionUnlock = 8,

    /// <summary>A session has changed its status to or from remote controlled mode.</summary>
    SessionRemoteControl = 9,
}

/// <summary>Defines identifiers that represent categories of user preferences.</summary>
public enum UserPreferenceCategory
{
    /// <summary>Accessibility settings.</summary>
    Accessibility = 1,

    /// <summary>System colors.</summary>
    Color = 2,

    /// <summary>Desktop settings.</summary>
    Desktop = 3,

    /// <summary>User preferences not associated with any other category.</summary>
    General = 4,

    /// <summary>Icon settings.</summary>
    Icon = 5,

    /// <summary>Keyboard settings.</summary>
    Keyboard = 6,

    /// <summary>Menu settings.</summary>
    Menu = 7,

    /// <summary>Mouse settings.</summary>
    Mouse = 8,

    /// <summary>Policy settings.</summary>
    Policy = 9,

    /// <summary>The power settings.</summary>
    Power = 10,

    /// <summary>Screensaver settings.</summary>
    Screensaver = 11,

    /// <summary>The dimensions and characteristics of windows on the screen.</summary>
    Window = 12,

    /// <summary>Changes in user preferences for regional settings, such as the date and time format.</summary>
    Locale = 13,

    /// <summary>Visual styles.</summary>
    VisualStyle = 14,
}

/// <summary>Provides data for the <see cref="SystemEvents.PowerModeChanged"/> event.</summary>
public class PowerModeChangedEventArgs : EventArgs
{
    /// <summary>Initializes a new instance of the class with the specified power mode event type.</summary>
    public PowerModeChangedEventArgs(PowerModes mode) => Mode = mode;

    /// <summary>Gets the power mode event type.</summary>
    public PowerModes Mode { get; }
}

/// <summary>Represents the method that will handle the <see cref="SystemEvents.PowerModeChanged"/> event.</summary>
public delegate void PowerModeChangedEventHandler(object sender, PowerModeChangedEventArgs e);

/// <summary>Provides data for the <see cref="SystemEvents.SessionEnded"/> event.</summary>
public class SessionEndedEventArgs : EventArgs
{
    /// <summary>Initializes a new instance of the class.</summary>
    public SessionEndedEventArgs(SessionEndReasons reason) => Reason = reason;

    /// <summary>Gets how the session ended.</summary>
    public SessionEndReasons Reason { get; }
}

/// <summary>Represents the method that will handle the <see cref="SystemEvents.SessionEnded"/> event.</summary>
public delegate void SessionEndedEventHandler(object sender, SessionEndedEventArgs e);

/// <summary>Provides data for the <see cref="SystemEvents.SessionEnding"/> event.</summary>
public class SessionEndingEventArgs : EventArgs
{
    /// <summary>Initializes a new instance of the class.</summary>
    public SessionEndingEventArgs(SessionEndReasons reason) => Reason = reason;

    /// <summary>Gets or sets a value indicating whether to cancel the user request to end the session.</summary>
    public bool Cancel { get; set; }

    /// <summary>Gets the reason the session is ending.</summary>
    public SessionEndReasons Reason { get; }
}

/// <summary>Represents the method that will handle the <see cref="SystemEvents.SessionEnding"/> event.</summary>
public delegate void SessionEndingEventHandler(object sender, SessionEndingEventArgs e);

/// <summary>Provides data for the <see cref="SystemEvents.SessionSwitch"/> event.</summary>
public class SessionSwitchEventArgs : EventArgs
{
    /// <summary>Initializes a new instance of the class.</summary>
    public SessionSwitchEventArgs(SessionSwitchReason reason) => Reason = reason;

    /// <summary>Gets the reason for the session switch.</summary>
    public SessionSwitchReason Reason { get; }
}

/// <summary>Represents the method that will handle the <see cref="SystemEvents.SessionSwitch"/> event.</summary>
public delegate void SessionSwitchEventHandler(object sender, SessionSwitchEventArgs e);

/// <summary>Provides data for the <see cref="SystemEvents.TimerElapsed"/> event.</summary>
public class TimerElapsedEventArgs : EventArgs
{
    /// <summary>Initializes a new instance of the class.</summary>
    public TimerElapsedEventArgs(IntPtr timerId) => TimerId = timerId;

    /// <summary>Gets the ID number for the timer.</summary>
    public IntPtr TimerId { get; }
}

/// <summary>Represents the method that will handle the <see cref="SystemEvents.TimerElapsed"/> event.</summary>
public delegate void TimerElapsedEventHandler(object sender, TimerElapsedEventArgs e);

/// <summary>Provides data for the <see cref="SystemEvents.UserPreferenceChanged"/> event.</summary>
public class UserPreferenceChangedEventArgs : EventArgs
{
    /// <summary>Initializes a new instance of the class.</summary>
    public UserPreferenceChangedEventArgs(UserPreferenceCategory category) => Category = category;

    /// <summary>Gets the category of user preferences that has changed.</summary>
    public UserPreferenceCategory Category { get; }
}

/// <summary>Represents the method that will handle the <see cref="SystemEvents.UserPreferenceChanged"/> event.</summary>
public delegate void UserPreferenceChangedEventHandler(object sender, UserPreferenceChangedEventArgs e);

/// <summary>Provides data for the <see cref="SystemEvents.UserPreferenceChanging"/> event.</summary>
public class UserPreferenceChangingEventArgs : EventArgs
{
    /// <summary>Initializes a new instance of the class.</summary>
    public UserPreferenceChangingEventArgs(UserPreferenceCategory category) => Category = category;

    /// <summary>Gets the category of user preferences that is changing.</summary>
    public UserPreferenceCategory Category { get; }
}

/// <summary>Represents the method that will handle the <see cref="SystemEvents.UserPreferenceChanging"/> event.</summary>
public delegate void UserPreferenceChangingEventHandler(object sender, UserPreferenceChangingEventArgs e);
