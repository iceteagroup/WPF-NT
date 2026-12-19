// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The symbols of <see cref="SymbolIcon"/>: the names of WinUI's <c>Symbol</c> (for XAML and code coming from there),
/// drawn by WPF NT as outline paths. The common commands and objects have outlines of their own; the others are drawn
/// with a related symbol's outline (Audio as Volume, Pictures as Camera...), or as an outlined square.
/// </summary>
public enum Symbol
{
    /// <summary>No symbol.</summary>
    None = 0,
#pragma warning disable CS1591 // The names are the descriptions.
    Add, Remove, Cancel, Clear, Accept, Back, Forward, Up, Previous, Next, More, GlobalNavigationButton,
    Home, Setting, Edit, Save, Delete, Undo, Redo, Refresh, Sync, Download, Upload,
    Mail, Find, ZoomIn, ZoomOut, Help, Important, Pin, Contact, People, Calendar, Clock, Phone, Message, Send,
    Attach, Link, Share, Folder, OpenFile, Document, Copy, Cut, Paste, Print, Filter, Sort, List, ViewAll,
    Favorite, Like, Flag, Map, World, Camera, Video, Play, Pause, Stop, Volume, Mute, Emoji, Shop, Library,
    Permissions, Ringer, Microphone, Tag, FullScreen, BackToWindow,

    // The rest of WinUI's names: drawn with a related symbol's outline, or as an outlined square (no drawing of their own).
    TwoPage, LeaveChat, MailForward, Crop, RotateCamera, OpenPane, ClosePane, PreviewLink, Globe, Trim, AttachCamera,
    Bookmarks, ProtectedDocument, Page, Bullets, Comment, MailFilled, ContactInfo, HangUp, MapPin, VideoChat, Switch,
    Rename, MusicInfo, Go, Keyboard, DockLeft, DockRight, DockBottom, Remote, Rotate, Shuffle, SelectAll, Orientation,
    Import, ImportAll, BrowsePhotos, WebCam, Pictures, SaveLocal, Caption, ShowResults, Repair, Page2, CalendarDay,
    CalendarWeek, Character, MailReplyAll, Read, Account, ShowBcc, HideBcc, Emoji2, MailReply, SlideShow, Manage,
    AllApps, DisconnectDrive, MapDrive, NewWindow, OpenWith, ContactPresence, Priority, GoToToday, Font, FontColor,
    Contact2, Audio, Placeholder, View, SetLockScreen, SetTile, ClosedCaption, StopSlideShow, Highlight,
    DisableUpdates, UnFavorite, UnPin, OpenLocal, Italic, Underline, Bold, MoveToFolder, LikeDislike, Dislike,
    AlignRight, AlignCenter, AlignLeft, Zoom, OtherUser, Admin, Street, ClearSelection, FontDecrease, FontIncrease,
    FontSize, CellPhone, ReShare, RepeatOne, RepeatAll, OutlineStar, SolidStar, Calculator, Directions, Target,
    PhoneBook, Memo, PostUpdate, NewFolder, CalendarReply, UnSyncFolder, ReportHacked, SyncFolder, BlockContact,
    SwitchApps, AddFriend, TouchPointer, GoToStart, ZeroBars, OneBar, TwoBars, ThreeBars, FourBars, Scan, Preview,
    XboxOneConsole,
#pragma warning restore CS1591
}

/// <summary>The geometries of the <see cref="Symbol"/>s (24 by 24, stroked; a few filled).</summary>
internal static class Symbols
{
    private static readonly Dictionary<Symbol, string> s_paths = new()
    {
        [Symbol.Add] = "M12,5 L12,19 M5,12 L19,12",
        [Symbol.Remove] = "M5,12 L19,12",
        [Symbol.Cancel] = "M6,6 L18,18 M18,6 L6,18",
        [Symbol.Clear] = "M6,6 L18,18 M18,6 L6,18",
        [Symbol.Accept] = "M5,12.5 L10,17.5 L19,7",
        [Symbol.Back] = "M20,12 L4,12 M10,6 L4,12 L10,18",
        [Symbol.Forward] = "M4,12 L20,12 M14,6 L20,12 L14,18",
        [Symbol.Up] = "M12,20 L12,4 M6,10 L12,4 L18,10",
        [Symbol.Previous] = "M15,6 L9,12 L15,18",
        [Symbol.Next] = "M9,6 L15,12 L9,18",
        [Symbol.More] = "M5,12 A1,1 0 1 1 5.01,12 M12,12 A1,1 0 1 1 12.01,12 M19,12 A1,1 0 1 1 19.01,12",
        [Symbol.GlobalNavigationButton] = "M4,7 L20,7 M4,12 L20,12 M4,17 L20,17",
        [Symbol.Home] = "M4,10.5 L12,4 L20,10.5 L20,20 L14.5,20 L14.5,14 L9.5,14 L9.5,20 L4,20 Z",
        [Symbol.Setting] = "M12,9 A3,3 0 1 1 11.99,9 Z M12,6 A6,6 0 1 1 11.99,6 Z M12,2.5 L12,4 M12,20 L12,21.5 M2.5,12 L4,12 M20,12 L21.5,12 " +
                           "M5.3,5.3 L6.3,6.3 M17.7,17.7 L18.7,18.7 M5.3,18.7 L6.3,17.7 M17.7,6.3 L18.7,5.3",
        [Symbol.Edit] = "M4,20 L4.8,16 L16,4.8 A2.26,2.26 0 0 1 19.2,8 L8,19.2 Z M14,7 L17,10",
        [Symbol.Save] = "M5,4 L16,4 L20,8 L20,20 L4,20 L4,4 Z M8,4 L8,9 L15,9 L15,4 M7,20 L7,14 L17,14 L17,20",
        [Symbol.Delete] = "M4,7 L20,7 M9,7 L9,4 L15,4 L15,7 M6,7 L7,20 L17,20 L18,7 M10,11 L10,16 M14,11 L14,16",
        [Symbol.Undo] = "M9,6 L4,11 L9,16 M4,11 L14,11 A5,5 0 0 1 14,21 L11,21",
        [Symbol.Redo] = "M15,6 L20,11 L15,16 M20,11 L10,11 A5,5 0 0 0 10,21 L13,21",
        [Symbol.Refresh] = "M20,12 A8,8 0 1 1 17.7,6.3 M18,2.5 L18,6.5 L14,6.5",
        [Symbol.Sync] = "M4,12 A8,8 0 0 1 18,6.5 M18,2.5 L18,6.5 L14,6.5 M20,12 A8,8 0 0 1 6,17.5 M6,21.5 L6,17.5 L10,17.5",
        [Symbol.Download] = "M12,4 L12,16 M7,11 L12,16 L17,11 M5,20 L19,20",
        [Symbol.Upload] = "M12,16 L12,4 M7,9 L12,4 L17,9 M5,20 L19,20",
        [Symbol.Mail] = "M3,6 L21,6 L21,18 L3,18 Z M3,6 L12,13 L21,6",
        [Symbol.Find] = "M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.2,15.2 L20,20",
        [Symbol.ZoomIn] = "M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.2,15.2 L20,20 M8,10.5 L13,10.5 M10.5,8 L10.5,13",
        [Symbol.ZoomOut] = "M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.2,15.2 L20,20 M8,10.5 L13,10.5",
        [Symbol.Help] = "M12,3 A9,9 0 1 1 11.99,3 Z M9.5,9.5 A2.5,2.5 0 1 1 13,11.8 C12.3,12.2 12,12.8 12,13.5 M12,17 L12,17.2",
        [Symbol.Important] = "M12,4 L12,14 M12,18.5 L12,18.7",
        [Symbol.Pin] = "M9,3 L15,3 M10,3 L10,10 L6,14 L18,14 L14,10 L14,3 M12,14 L12,21",
        [Symbol.Contact] = "M12,4 A4,4 0 1 1 11.99,4 Z M4.5,20 C5,15.5 19,15.5 19.5,20",
        [Symbol.People] = "M9,5 A3.5,3.5 0 1 1 8.99,5 Z M2.5,19 C3,15 15,15 15.5,19 M16,5.3 A3,3 0 1 1 15.99,5.3 M17,14.5 C19.5,14.8 21,16.3 21.5,19",
        [Symbol.Calendar] = "M4,6 L20,6 L20,20 L4,20 Z M4,10 L20,10 M8,3.5 L8,7.5 M16,3.5 L16,7.5",
        [Symbol.Clock] = "M12,3 A9,9 0 1 1 11.99,3 Z M12,7 L12,12 L15.5,14",
        [Symbol.Phone] = "M6.5,3.5 L9.5,3.5 L11,8 L8.8,9.5 C9.8,11.8 12.2,14.2 14.5,15.2 L16,13 L20.5,14.5 L20.5,17.5 C20.5,19 19,20.5 17.5,20.5 C10,20 4,14 3.5,6.5 C3.5,5 5,3.5 6.5,3.5 Z",
        [Symbol.Message] = "M4,5 L20,5 L20,16 L10,16 L6,20 L6,16 L4,16 Z",
        [Symbol.Send] = "M3,12 L21,4 L14,21 L11,13 Z M11,13 L21,4",
        [Symbol.Attach] = "M16.5,7 L8.5,15 A2,2 0 0 0 11.3,17.8 L19,10 A4,4 0 0 0 13.3,4.3 L5.5,12.2 A6,6 0 0 0 14,20.6 L19.5,15",
        [Symbol.Link] = "M10,14 L14,10 M8.5,11.5 L6,14 A3.5,3.5 0 0 0 11,19 L13.5,16.5 M15.5,12.5 L18,10 A3.5,3.5 0 0 0 13,5 L10.5,7.5",
        [Symbol.Share] = "M18,5 A2.5,2.5 0 1 1 17.99,5 Z M6,9.5 A2.5,2.5 0 1 1 5.99,9.5 Z M18,14 A2.5,2.5 0 1 1 17.99,14 Z M8.2,11 L15.8,7 M8.2,13 L15.8,17",
        [Symbol.Folder] = "M3,6 L9,6 L11,8 L21,8 L21,19 L3,19 Z",
        [Symbol.OpenFile] = "M3,19 L3,6 L9,6 L11,8 L19,8 L19,10 M3,19 L6,10 L22,10 L19,19 Z",
        [Symbol.Document] = "M6,3 L14,3 L19,8 L19,21 L6,21 Z M14,3 L14,8 L19,8 M9,13 L16,13 M9,17 L16,17",
        [Symbol.Copy] = "M8,8 L20,8 L20,20 L8,20 Z M4,16 L4,4 L16,4",
        [Symbol.Cut] = "M6,15.5 A2.5,2.5 0 1 1 5.99,15.5 Z M18,15.5 A2.5,2.5 0 1 1 17.99,15.5 Z M7.8,16.2 L17,3 M16.2,16.2 L7,3",
        [Symbol.Paste] = "M8,5 L5,5 L5,21 L19,21 L19,5 L16,5 M9,3 L15,3 L15,7 L9,7 Z",
        [Symbol.Print] = "M7,9 L7,3 L17,3 L17,9 M7,17 L4,17 L4,9 L20,9 L20,17 L17,17 M7,14 L17,14 L17,21 L7,21 Z",
        [Symbol.Filter] = "M4,5 L20,5 L14,12.5 L14,19 L10,21 L10,12.5 Z",
        [Symbol.Sort] = "M7,4 L7,20 M3.5,16.5 L7,20 L10.5,16.5 M17,20 L17,4 M13.5,7.5 L17,4 L20.5,7.5",
        [Symbol.List] = "M8,6 L20,6 M8,12 L20,12 M8,18 L20,18 M4,6 L4.01,6 M4,12 L4.01,12 M4,18 L4.01,18",
        [Symbol.ViewAll] = "M4,4 L10,4 L10,10 L4,10 Z M14,4 L20,4 L20,10 L14,10 Z M4,14 L10,14 L10,20 L4,20 Z M14,14 L20,14 L20,20 L14,20 Z",
        [Symbol.Favorite] = "M12,3.5 L14.6,9 L20.5,9.6 L16,13.6 L17.3,19.5 L12,16.5 L6.7,19.5 L8,13.6 L3.5,9.6 L9.4,9 Z",
        [Symbol.Like] = "M7,10 L7,20 M7,10 L11,3.5 C12.5,3.5 13.5,4.5 13,6.5 L12.3,9.5 L18.5,9.5 C19.8,9.5 20.6,10.7 20.2,12 L18.2,18.6 C17.9,19.4 17.2,20 16.3,20 L4,20 L4,10 Z",
        [Symbol.Flag] = "M5,21 L5,4 M5,4 L17,4 L14.5,8 L17,12 L5,12",
        [Symbol.Map] = "M3,6 L9,3.5 L15,6 L21,3.5 L21,18 L15,20.5 L9,18 L3,20.5 Z M9,3.5 L9,18 M15,6 L15,20.5",
        [Symbol.World] = "M12,3 A9,9 0 1 1 11.99,3 Z M3,12 L21,12 M12,3 C9,6 9,18 12,21 M12,3 C15,6 15,18 12,21",
        [Symbol.Camera] = "M4,8 L8,8 L9.5,5 L14.5,5 L16,8 L20,8 L20,19 L4,19 Z M12,10 A3,3 0 1 1 11.99,10 Z",
        [Symbol.Video] = "M3,7 L15,7 L15,17 L3,17 Z M15,11 L21,7.5 L21,16.5 L15,13",
        [Symbol.Play] = "M8,5 L19,12 L8,19 Z",
        [Symbol.Pause] = "M8,5 L8,19 M16,5 L16,19",
        [Symbol.Stop] = "M6,6 L18,6 L18,18 L6,18 Z",
        [Symbol.Volume] = "M4,9 L8,9 L13,5 L13,19 L8,15 L4,15 Z M16.5,9 C17.8,10.5 17.8,13.5 16.5,15 M19,6.5 C21.7,9.5 21.7,14.5 19,17.5",
        [Symbol.Mute] = "M4,9 L8,9 L13,5 L13,19 L8,15 L4,15 Z M16,9.5 L21,14.5 M21,9.5 L16,14.5",
        [Symbol.Emoji] = "M12,3 A9,9 0 1 1 11.99,3 Z M8.5,14 C10,16.5 14,16.5 15.5,14 M9,9.5 L9,9.7 M15,9.5 L15,9.7",
        [Symbol.Shop] = "M5,8 L19,8 L18,21 L6,21 Z M9,8 L9,6 A3,3 0 0 1 15,6 L15,8",
        [Symbol.Library] = "M4,4 L8,4 L8,20 L4,20 Z M10,4 L14,4 L14,20 L10,20 Z M16,5 L19.5,4 L22,19 L18.5,20 Z",
        [Symbol.Permissions] = "M6,11 L18,11 L18,21 L6,21 Z M8.5,11 L8.5,8 A3.5,3.5 0 0 1 15.5,8 L15.5,11",
        [Symbol.Ringer] = "M6,16 L6,11 A6,6 0 0 1 18,11 L18,16 L20,18 L4,18 Z M10,20.5 A2,2 0 0 0 14,20.5",
        [Symbol.Microphone] = "M12,3 A3,3 0 0 1 15,6 L15,12 A3,3 0 0 1 9,12 L9,6 A3,3 0 0 1 12,3 Z M5.5,11.5 A6.5,6.5 0 0 0 18.5,11.5 M12,18 L12,21",
        [Symbol.Tag] = "M3,12 L3,4 L11,4 L20.5,13.5 L13.5,20.5 Z M7.5,8 L7.6,8",
        [Symbol.FullScreen] = "M4,9 L4,4 L9,4 M15,4 L20,4 L20,9 M20,15 L20,20 L15,20 M9,20 L4,20 L4,15",
        [Symbol.BackToWindow] = "M9,4 L9,9 L4,9 M15,4 L15,9 L20,9 M20,15 L15,15 L15,20 M9,20 L9,15 L4,15",
    };

    // WinUI's names without an outline of their own: the related symbol's outline.
    private static readonly Dictionary<Symbol, Symbol> s_aliases = new()
    {
        [Symbol.TwoPage] = Symbol.Document,
        [Symbol.Page] = Symbol.Document,
        [Symbol.Page2] = Symbol.Document,
        [Symbol.ProtectedDocument] = Symbol.Permissions,
        [Symbol.PreviewLink] = Symbol.Link,
        [Symbol.MailForward] = Symbol.Mail,
        [Symbol.MailFilled] = Symbol.Mail,
        [Symbol.MailReply] = Symbol.Mail,
        [Symbol.MailReplyAll] = Symbol.Mail,
        [Symbol.Read] = Symbol.Mail,
        [Symbol.ShowBcc] = Symbol.Mail,
        [Symbol.HideBcc] = Symbol.Mail,
        [Symbol.RotateCamera] = Symbol.Camera,
        [Symbol.AttachCamera] = Symbol.Camera,
        [Symbol.WebCam] = Symbol.Camera,
        [Symbol.Pictures] = Symbol.Camera,
        [Symbol.BrowsePhotos] = Symbol.Camera,
        [Symbol.SlideShow] = Symbol.Camera,
        [Symbol.StopSlideShow] = Symbol.Camera,
        [Symbol.Globe] = Symbol.World,
        [Symbol.MapPin] = Symbol.Map,
        [Symbol.Street] = Symbol.Map,
        [Symbol.Directions] = Symbol.Map,
        [Symbol.Target] = Symbol.Map,
        [Symbol.Bookmarks] = Symbol.Library,
        [Symbol.Bullets] = Symbol.List,
        [Symbol.Comment] = Symbol.Message,
        [Symbol.Memo] = Symbol.Message,
        [Symbol.LeaveChat] = Symbol.Message,
        [Symbol.PostUpdate] = Symbol.Send,
        [Symbol.ReShare] = Symbol.Share,
        [Symbol.ContactInfo] = Symbol.Contact,
        [Symbol.Contact2] = Symbol.Contact,
        [Symbol.Account] = Symbol.Contact,
        [Symbol.OtherUser] = Symbol.Contact,
        [Symbol.Admin] = Symbol.Contact,
        [Symbol.ContactPresence] = Symbol.Contact,
        [Symbol.AddFriend] = Symbol.People,
        [Symbol.BlockContact] = Symbol.People,
        [Symbol.HangUp] = Symbol.Phone,
        [Symbol.CellPhone] = Symbol.Phone,
        [Symbol.PhoneBook] = Symbol.Phone,
        [Symbol.VideoChat] = Symbol.Video,
        [Symbol.Audio] = Symbol.Volume,
        [Symbol.MusicInfo] = Symbol.Volume,
        [Symbol.Rotate] = Symbol.Refresh,
        [Symbol.RepeatOne] = Symbol.Refresh,
        [Symbol.RepeatAll] = Symbol.Refresh,
        [Symbol.SyncFolder] = Symbol.Sync,
        [Symbol.UnSyncFolder] = Symbol.Sync,
        [Symbol.SaveLocal] = Symbol.Save,
        [Symbol.NewFolder] = Symbol.Folder,
        [Symbol.MoveToFolder] = Symbol.Folder,
        [Symbol.OpenLocal] = Symbol.OpenFile,
        [Symbol.OpenWith] = Symbol.OpenFile,
        [Symbol.Import] = Symbol.Download,
        [Symbol.ImportAll] = Symbol.Download,
        [Symbol.CalendarDay] = Symbol.Calendar,
        [Symbol.CalendarWeek] = Symbol.Calendar,
        [Symbol.CalendarReply] = Symbol.Calendar,
        [Symbol.GoToToday] = Symbol.Calendar,
        [Symbol.UnFavorite] = Symbol.Favorite,
        [Symbol.OutlineStar] = Symbol.Favorite,
        [Symbol.SolidStar] = Symbol.Favorite,
        [Symbol.UnPin] = Symbol.Pin,
        [Symbol.Zoom] = Symbol.ZoomIn,
        [Symbol.Go] = Symbol.Forward,
        [Symbol.GoToStart] = Symbol.Back,
        [Symbol.NewWindow] = Symbol.FullScreen,
        [Symbol.ShowResults] = Symbol.ViewAll,
        [Symbol.View] = Symbol.ViewAll,
        [Symbol.Preview] = Symbol.ViewAll,
        [Symbol.AllApps] = Symbol.ViewAll,
        [Symbol.SelectAll] = Symbol.ViewAll,
        [Symbol.ClearSelection] = Symbol.Clear,
        [Symbol.Emoji2] = Symbol.Emoji,
        [Symbol.LikeDislike] = Symbol.Like,
        [Symbol.Dislike] = Symbol.Like,
        [Symbol.Priority] = Symbol.Important,
        [Symbol.ReportHacked] = Symbol.Flag,
        [Symbol.Repair] = Symbol.Setting,
        [Symbol.Manage] = Symbol.Setting,
    };

    // The outline of the names with neither: a square, visibly a stand-in.
    private const string PlaceholderPath = "M6,6 L18,6 L18,18 L6,18 Z";

    private static readonly Dictionary<Symbol, Geometry> s_geometries = new();

    public static Geometry Geometry(Symbol symbol)
    {
        if (symbol == Symbol.None)
        {
            return null;
        }

        if (!s_paths.TryGetValue(symbol, out string data))
        {
            if (s_aliases.TryGetValue(symbol, out Symbol related))
            {
                return Geometry(related);
            }

            data = PlaceholderPath;
        }

        lock (s_geometries)
        {
            if (!s_geometries.TryGetValue(symbol, out Geometry geometry))
            {
                geometry = System.Windows.Media.Geometry.Parse(data);
                geometry.Freeze();
                s_geometries[symbol] = geometry;
            }

            return geometry;
        }
    }

    /// <summary>Symbols drawn filled as well as stroked.</summary>
    public static bool IsFilled(Symbol symbol) => symbol is Symbol.Play or Symbol.Stop;

    /// <summary>All symbols that have a geometry.</summary>
    public static IEnumerable<Symbol> All => s_paths.Keys;
}
