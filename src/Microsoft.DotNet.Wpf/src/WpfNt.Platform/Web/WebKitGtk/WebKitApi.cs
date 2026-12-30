// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#pragma warning disable IDE1006 // the native functions keep their C names

using System;
using System.Runtime.InteropServices;
using System.Text;

namespace WpfNt.Platform.Web.WebKitGtk;

/// <summary>
/// The WebKitGTK (webkit2gtk-4.1, GTK 3), GTK, GDK, cairo, libsoup 3 and GLib functions the WebKitGTK engine calls,
/// resolved at run time from the system's libraries (nothing is loaded when WebKitGTK is missing). WebKitGTK is LGPL
/// and used as a system library, never shipped with WPF NT. Only non-variadic functions are called, through function
/// pointers, so the engine is trimming- and NativeAOT-safe.
/// </summary>
internal static unsafe class WebKitApi
{
    // GdkEventType
    internal const int GDK_MOTION_NOTIFY = 3;
    internal const int GDK_BUTTON_PRESS = 4;
    internal const int GDK_2BUTTON_PRESS = 5;
    internal const int GDK_3BUTTON_PRESS = 6;
    internal const int GDK_BUTTON_RELEASE = 7;
    internal const int GDK_KEY_PRESS = 8;
    internal const int GDK_KEY_RELEASE = 9;
    internal const int GDK_ENTER_NOTIFY = 10;
    internal const int GDK_LEAVE_NOTIFY = 11;
    internal const int GDK_FOCUS_CHANGE = 12;
    internal const int GDK_SCROLL = 31;

    // GdkModifierType
    internal const uint GDK_SHIFT_MASK = 1;
    internal const uint GDK_CONTROL_MASK = 4;
    internal const uint GDK_MOD1_MASK = 8;
    internal const uint GDK_BUTTON1_MASK = 256;
    internal const uint GDK_BUTTON2_MASK = 512;
    internal const uint GDK_BUTTON3_MASK = 1024;
    internal const uint GDK_SUPER_MASK = 1 << 26;

    internal const int GDK_SCROLL_SMOOTH = 4;
    internal const int CAIRO_FORMAT_ARGB32 = 0;
    internal const int CAIRO_OPERATOR_SOURCE = 1;

    // WebKitLoadEvent
    internal const int WEBKIT_LOAD_STARTED = 0;
    internal const int WEBKIT_LOAD_COMMITTED = 2;
    internal const int WEBKIT_LOAD_FINISHED = 3;

    // WebKitPolicyDecisionType
    internal const int WEBKIT_POLICY_DECISION_TYPE_NAVIGATION_ACTION = 0;
    internal const int WEBKIT_POLICY_DECISION_TYPE_NEW_WINDOW_ACTION = 1;

    private static readonly object s_lock = new();
    private static bool s_loaded;
    private static string? s_error;

    // GLib, GObject, GIO
    internal static delegate* unmanaged<nint, void> g_free;
    internal static delegate* unmanaged<nuint, nint> g_malloc;
    internal static delegate* unmanaged<byte*, nint> g_strdup;
    internal static delegate* unmanaged<byte*, byte*> g_getenv;
    internal static delegate* unmanaged<int, delegate* unmanaged<nint, int>, nint, nint, uint> g_idle_add_full;
    internal static delegate* unmanaged<uint, int, byte*, nint> g_error_new_literal;
    internal static delegate* unmanaged<nint, void> g_error_free;
    internal static delegate* unmanaged<nint, void> g_list_free;
    internal static delegate* unmanaged<byte*, uint> g_quark_from_string;
    internal static delegate* unmanaged<uint, byte*> g_quark_to_string;
    internal static delegate* unmanaged<long, nint> g_date_time_new_from_unix_utc;
    internal static delegate* unmanaged<nint, long> g_date_time_to_unix;
    internal static delegate* unmanaged<nint, void> g_date_time_unref;
    internal static delegate* unmanaged<nint, byte*, nint, nint, nint, int, ulong> g_signal_connect_data;
    internal static delegate* unmanaged<nint, nint> g_object_ref;
    internal static delegate* unmanaged<nint, void> g_object_unref;
    internal static delegate* unmanaged<nuint, uint, byte**, GValue*, nint> g_object_new_with_properties;
    internal static delegate* unmanaged<GValue*, nuint, GValue*> g_value_init;
    internal static delegate* unmanaged<GValue*, byte*, void> g_value_set_string;
    internal static delegate* unmanaged<GValue*, nint, void> g_value_set_object;
    internal static delegate* unmanaged<GValue*, void> g_value_unset;
    internal static delegate* unmanaged<nint, nuint, int> g_type_check_instance_is_a;
    internal static delegate* unmanaged<nuint, byte*, uint, nint, uint, nint, int, nuint> g_type_register_static_simple;
    internal static delegate* unmanaged<nuint, GTypeQuery*, void> g_type_query;
    internal static delegate* unmanaged<nuint, nint> g_type_class_ref;
    internal static delegate* unmanaged<byte*, int, delegate* unmanaged<byte*, int, byte*, nint, void>, nint, uint> g_log_set_handler;
    internal static delegate* unmanaged<byte*, uint, void> g_log_remove_handler;
    internal static delegate* unmanaged<nint, nint, nint, nint> g_memory_input_stream_new_from_data;
    internal static delegate* unmanaged<nint, byte*, nuint, nuint*, nint, nint*, int> g_input_stream_read_all;

    // GTK, GDK
    internal static delegate* unmanaged<nint, nint, int> gtk_init_check;
    internal static delegate* unmanaged<void> gdk_error_trap_push;
    internal static delegate* unmanaged<void> gtk_main;
    internal static delegate* unmanaged<nuint> gtk_offscreen_window_get_type;
    internal static delegate* unmanaged<nuint> gtk_window_get_type;
    internal static delegate* unmanaged<nint, nint> gtk_widget_get_toplevel;
    internal static delegate* unmanaged<nint, int> gtk_widget_get_mapped;
    internal static delegate* unmanaged<nint, nint> gdk_offscreen_window_get_surface;
    internal static delegate* unmanaged<nint, nint, void> gtk_container_add;
    internal static delegate* unmanaged<nint, void> gtk_widget_show_all;
    internal static delegate* unmanaged<nint, void> gtk_widget_hide;
    internal static delegate* unmanaged<nint, int, int, void> gtk_widget_set_size_request;
    internal static delegate* unmanaged<nint, int, int, void> gtk_window_resize;
    internal static delegate* unmanaged<nint> gtk_settings_get_default;
    internal static delegate* unmanaged<nint, byte*, nint, byte*, void> gtk_settings_set_long_property;
    internal static delegate* unmanaged<nint, nint> gtk_widget_get_window;
    internal static delegate* unmanaged<nint, void> gtk_widget_grab_focus;
    internal static delegate* unmanaged<nint, void> gtk_widget_destroy;
    internal static delegate* unmanaged<nint, void> gtk_main_do_event;
    internal static delegate* unmanaged<int, nint> gdk_event_new;
    internal static delegate* unmanaged<nint, void> gdk_event_free;
    internal static delegate* unmanaged<nint, nint, void> gdk_event_set_device;
    internal static delegate* unmanaged<nint, nint, void> gdk_event_set_source_device;
    internal static delegate* unmanaged<nint> gdk_display_get_default;
    internal static delegate* unmanaged<nint, nint> gdk_display_get_default_seat;
    internal static delegate* unmanaged<nint, nint> gdk_seat_get_pointer;
    internal static delegate* unmanaged<nint, nint> gdk_seat_get_keyboard;
    internal static delegate* unmanaged<nint, nint> gdk_keymap_get_for_display;
    internal static delegate* unmanaged<nint, uint, nint*, int*, int> gdk_keymap_get_entries_for_keyval;
    internal static delegate* unmanaged<uint, uint> gdk_unicode_to_keyval;
    internal static delegate* unmanaged<byte*, uint> gdk_keyval_from_name;

    // cairo
    internal static delegate* unmanaged<nint, int, int, int, int, nint> cairo_image_surface_create_for_data;
    internal static delegate* unmanaged<nint, nint> cairo_create;
    internal static delegate* unmanaged<nint, void> cairo_destroy;
    internal static delegate* unmanaged<nint, nint, double, double, void> cairo_set_source_surface;
    internal static delegate* unmanaged<nint, int, void> cairo_set_operator;
    internal static delegate* unmanaged<nint, double, double, double, double, void> cairo_rectangle;
    internal static delegate* unmanaged<nint, void> cairo_clip;
    internal static delegate* unmanaged<nint, void> cairo_paint;
    internal static delegate* unmanaged<nint, void> cairo_surface_flush;
    internal static delegate* unmanaged<nint, void> cairo_surface_destroy;
    internal static delegate* unmanaged<nint, delegate* unmanaged<nint, byte*, uint, int>, nint, int> cairo_surface_write_to_png_stream;

    // libsoup 3
    internal static delegate* unmanaged<int, nint> soup_message_headers_new;
    internal static delegate* unmanaged<nint, byte*, byte*, void> soup_message_headers_append;
    internal static delegate* unmanaged<nint, delegate* unmanaged<byte*, byte*, nint, void>, nint, void> soup_message_headers_foreach;
    internal static delegate* unmanaged<byte*, byte*, byte*, byte*, int, nint> soup_cookie_new;
    internal static delegate* unmanaged<nint, byte*> soup_cookie_get_name;
    internal static delegate* unmanaged<nint, byte*> soup_cookie_get_value;
    internal static delegate* unmanaged<nint, byte*> soup_cookie_get_domain;
    internal static delegate* unmanaged<nint, byte*> soup_cookie_get_path;
    internal static delegate* unmanaged<nint, nint> soup_cookie_get_expires;
    internal static delegate* unmanaged<nint, int> soup_cookie_get_http_only;
    internal static delegate* unmanaged<nint, int> soup_cookie_get_secure;
    internal static delegate* unmanaged<nint, int> soup_cookie_get_same_site_policy;
    internal static delegate* unmanaged<nint, nint, void> soup_cookie_set_expires;
    internal static delegate* unmanaged<nint, int, void> soup_cookie_set_http_only;
    internal static delegate* unmanaged<nint, int, void> soup_cookie_set_secure;
    internal static delegate* unmanaged<nint, int, void> soup_cookie_set_same_site_policy;
    internal static delegate* unmanaged<nint, void> soup_cookie_free;

    // JavaScriptCore
    internal static delegate* unmanaged<nint, byte*> jsc_value_to_string;
    internal static delegate* unmanaged<nint, uint, byte*> jsc_value_to_json;
    internal static delegate* unmanaged<nint, int> jsc_value_is_undefined;

    // WebKitGTK
    internal static delegate* unmanaged<uint> webkit_get_major_version;
    internal static delegate* unmanaged<uint> webkit_get_minor_version;
    internal static delegate* unmanaged<uint> webkit_get_micro_version;
    internal static delegate* unmanaged<nuint> webkit_web_view_get_type;
    internal static delegate* unmanaged<nuint> webkit_website_data_manager_get_type;
    internal static delegate* unmanaged<nint> webkit_website_data_manager_new_ephemeral;
    internal static delegate* unmanaged<nint, nint> webkit_web_context_new_with_website_data_manager;
    internal static delegate* unmanaged<nint, nint> webkit_web_context_get_website_data_manager;
    internal static delegate* unmanaged<nint, int, void> webkit_web_context_set_sandbox_enabled;
    internal static delegate* unmanaged<nint, byte*, delegate* unmanaged<nint, nint, void>, nint, nint, void> webkit_web_context_register_uri_scheme;
    internal static delegate* unmanaged<nint, nint> webkit_web_context_get_security_manager;
    internal static delegate* unmanaged<nint, byte*, void> webkit_security_manager_register_uri_scheme_as_secure;
    internal static delegate* unmanaged<nint, byte*, void> webkit_security_manager_register_uri_scheme_as_cors_enabled;
    internal static delegate* unmanaged<nint, byte**, void> webkit_web_context_set_preferred_languages;
    internal static delegate* unmanaged<nint, nint> webkit_web_context_get_cookie_manager;
    internal static delegate* unmanaged<nint, byte*, int, void> webkit_cookie_manager_set_persistent_storage;
    internal static delegate* unmanaged<nint, byte*, nint, delegate* unmanaged<nint, nint, nint, void>, nint, void> webkit_cookie_manager_get_cookies;
    internal static delegate* unmanaged<nint, nint, nint*, nint> webkit_cookie_manager_get_cookies_finish;
    internal static delegate* unmanaged<nint, nint, delegate* unmanaged<nint, nint, nint, void>, nint, void> webkit_cookie_manager_get_all_cookies;
    internal static delegate* unmanaged<nint, nint, nint*, nint> webkit_cookie_manager_get_all_cookies_finish;
    internal static delegate* unmanaged<nint, nint, nint, delegate* unmanaged<nint, nint, nint, void>, nint, void> webkit_cookie_manager_add_cookie;
    internal static delegate* unmanaged<nint, nint, nint*, int> webkit_cookie_manager_add_cookie_finish;
    internal static delegate* unmanaged<nint, nint, nint, delegate* unmanaged<nint, nint, nint, void>, nint, void> webkit_cookie_manager_delete_cookie;
    internal static delegate* unmanaged<nint, nint, nint*, int> webkit_cookie_manager_delete_cookie_finish;
    internal static delegate* unmanaged<nint, int, long, nint, delegate* unmanaged<nint, nint, nint, void>, nint, void> webkit_website_data_manager_clear;
    internal static delegate* unmanaged<nint, nint, nint*, int> webkit_website_data_manager_clear_finish;
    internal static delegate* unmanaged<nint> webkit_user_content_manager_new;
    internal static delegate* unmanaged<nint, byte*, int> webkit_user_content_manager_register_script_message_handler;
    internal static delegate* unmanaged<nint, nint, void> webkit_user_content_manager_add_script;
    internal static delegate* unmanaged<nint, nint, void> webkit_user_content_manager_remove_script;
    internal static delegate* unmanaged<byte*, int, int, nint, nint, nint> webkit_user_script_new;
    internal static delegate* unmanaged<nint, void> webkit_user_script_unref;
    internal static delegate* unmanaged<nint, nint> webkit_javascript_result_get_js_value;
    internal static delegate* unmanaged<nint, byte*, void> webkit_web_view_load_uri;
    internal static delegate* unmanaged<nint, byte*, byte*, void> webkit_web_view_load_html;
    internal static delegate* unmanaged<nint, void> webkit_web_view_reload;
    internal static delegate* unmanaged<nint, void> webkit_web_view_stop_loading;
    internal static delegate* unmanaged<nint, void> webkit_web_view_go_back;
    internal static delegate* unmanaged<nint, void> webkit_web_view_go_forward;
    internal static delegate* unmanaged<nint, int> webkit_web_view_can_go_back;
    internal static delegate* unmanaged<nint, int> webkit_web_view_can_go_forward;
    internal static delegate* unmanaged<nint, byte*> webkit_web_view_get_uri;
    internal static delegate* unmanaged<nint, byte*> webkit_web_view_get_title;
    internal static delegate* unmanaged<nint, byte*, nint, byte*, byte*, nint, delegate* unmanaged<nint, nint, nint, void>, nint, void> webkit_web_view_evaluate_javascript;
    internal static delegate* unmanaged<nint, nint, nint*, nint> webkit_web_view_evaluate_javascript_finish;
    internal static delegate* unmanaged<nint, nint> webkit_web_view_get_settings;
    internal static delegate* unmanaged<nint, int, void> webkit_settings_set_enable_javascript;
    internal static delegate* unmanaged<nint, int, void> webkit_settings_set_enable_developer_extras;
    internal static delegate* unmanaged<nint, int> webkit_settings_get_enable_developer_extras;
    internal static delegate* unmanaged<nint, int, void> webkit_settings_set_enable_media_stream;
    internal static delegate* unmanaged<nint, byte*, void> webkit_settings_set_user_agent;
    internal static delegate* unmanaged<nint, byte*> webkit_settings_get_user_agent;
    internal static delegate* unmanaged<nint, double, void> webkit_web_view_set_zoom_level;
    internal static delegate* unmanaged<nint, GdkRGBA*, void> webkit_web_view_set_background_color;
    internal static delegate* unmanaged<nint, nint> webkit_web_view_get_inspector;
    internal static delegate* unmanaged<nint, void> webkit_web_inspector_show;
    internal static delegate* unmanaged<nint, nint> webkit_web_inspector_get_web_view;
    internal static delegate* unmanaged<nint, int> webkit_web_inspector_is_attached;
    internal static delegate* unmanaged<nint, void> webkit_web_inspector_detach;
    internal static delegate* unmanaged<nint, nint> webkit_web_view_get_main_resource;
    internal static delegate* unmanaged<nint, nint> webkit_web_resource_get_response;
    internal static delegate* unmanaged<nint, uint> webkit_uri_response_get_status_code;
    internal static delegate* unmanaged<nint, nint> webkit_web_view_get_back_forward_list;
    internal static delegate* unmanaged<nint, void> webkit_policy_decision_use;
    internal static delegate* unmanaged<nint, void> webkit_policy_decision_ignore;
    internal static delegate* unmanaged<nint, nint> webkit_navigation_policy_decision_get_navigation_action;
    internal static delegate* unmanaged<nint, nint> webkit_navigation_action_get_request;
    internal static delegate* unmanaged<nint, int> webkit_navigation_action_is_user_gesture;
    internal static delegate* unmanaged<nint, int> webkit_navigation_action_is_redirect;
    internal static delegate* unmanaged<nint, byte*> webkit_navigation_action_get_frame_name;
    internal static delegate* unmanaged<nint, byte*> webkit_uri_request_get_uri;
    internal static delegate* unmanaged<nint, byte*> webkit_uri_request_get_http_method;
    internal static delegate* unmanaged<nint, nint> webkit_uri_request_get_http_headers;
    internal static delegate* unmanaged<nint, byte*> webkit_uri_scheme_request_get_uri;
    internal static delegate* unmanaged<nint, byte*> webkit_uri_scheme_request_get_http_method;
    internal static delegate* unmanaged<nint, nint> webkit_uri_scheme_request_get_http_headers;
    internal static delegate* unmanaged<nint, nint> webkit_uri_scheme_request_get_http_body;
    internal static delegate* unmanaged<nint, nint> webkit_uri_scheme_request_get_web_view;
    internal static delegate* unmanaged<nint, nint, void> webkit_uri_scheme_request_finish_error;
    internal static delegate* unmanaged<nint, long, nint> webkit_uri_scheme_response_new;
    internal static delegate* unmanaged<nint, uint, byte*, void> webkit_uri_scheme_response_set_status;
    internal static delegate* unmanaged<nint, byte*, void> webkit_uri_scheme_response_set_content_type;
    internal static delegate* unmanaged<nint, nint, void> webkit_uri_scheme_response_set_http_headers;
    internal static delegate* unmanaged<nint, nint, void> webkit_uri_scheme_request_finish_with_response;
    internal static delegate* unmanaged<nint, void> webkit_permission_request_allow;
    internal static delegate* unmanaged<nint, void> webkit_permission_request_deny;
    internal static delegate* unmanaged<nuint> webkit_geolocation_permission_request_get_type;
    internal static delegate* unmanaged<nuint> webkit_notification_permission_request_get_type;
    internal static delegate* unmanaged<nuint> webkit_user_media_permission_request_get_type;
    internal static delegate* unmanaged<nint, int> webkit_user_media_permission_is_for_audio_device;
    internal static delegate* unmanaged<nint, int> webkit_user_media_permission_is_for_video_device;
    internal static delegate* unmanaged<nuint> webkit_clipboard_permission_request_get_type;
    internal static delegate* unmanaged<nint, byte*> webkit_authentication_request_get_host;
    internal static delegate* unmanaged<nint, uint> webkit_authentication_request_get_port;
    internal static delegate* unmanaged<nint, byte*> webkit_authentication_request_get_realm;
    internal static delegate* unmanaged<nint, int> webkit_authentication_request_get_scheme;
    internal static delegate* unmanaged<nint, int> webkit_authentication_request_is_for_proxy;
    internal static delegate* unmanaged<nint, nint, void> webkit_authentication_request_authenticate;
    internal static delegate* unmanaged<nint, void> webkit_authentication_request_cancel;
    internal static delegate* unmanaged<nint, nint> webkit_authentication_request_get_security_origin;
    internal static delegate* unmanaged<nint, byte*> webkit_security_origin_to_string;
    internal static delegate* unmanaged<nint, void> webkit_security_origin_unref;
    internal static delegate* unmanaged<byte*, byte*, int, nint> webkit_credential_new;
    internal static delegate* unmanaged<nint, void> webkit_credential_free;
    internal static delegate* unmanaged<nint, int> webkit_hit_test_result_context_is_link;
    internal static delegate* unmanaged<nint, int> webkit_hit_test_result_context_is_editable;
    internal static delegate* unmanaged<nint, byte*> webkit_hit_test_result_get_link_uri;
    internal static delegate* unmanaged<nint, uint> webkit_option_menu_get_n_items;
    internal static delegate* unmanaged<nint, uint, nint> webkit_option_menu_get_item;
    internal static delegate* unmanaged<nint, byte*> webkit_option_menu_item_get_label;
    internal static delegate* unmanaged<nint, int> webkit_option_menu_item_is_enabled;
    internal static delegate* unmanaged<nint, int> webkit_option_menu_item_is_selected;
    internal static delegate* unmanaged<nint, int> webkit_option_menu_item_is_group_label;
    internal static delegate* unmanaged<nint, uint, void> webkit_option_menu_activate_item;
    internal static delegate* unmanaged<nint, void> webkit_option_menu_close;

    /// <summary>Loads the libraries and functions once; returns false with <paramref name="error"/> when WebKitGTK cannot be used.</summary>
    internal static bool EnsureLoaded(out string? error)
    {
        lock (s_lock)
        {
            if (!s_loaded && s_error is null)
            {
                s_error = Load();
                s_loaded = s_error is null;
            }

            error = s_error;
            return s_loaded;
        }
    }

    [DllImport("libc", EntryPoint = "setenv")]
    private static extern int SetEnv([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, int overwrite);

    /// <summary>
    /// JavaScriptCore, loaded into this process with WebKitGTK, installs signal handlers of its own: for SIGSEGV and
    /// SIGBUS (WebAssembly's fault handling) and a signal that interrupts its threads (VM traps). .NET handles SIGSEGV
    /// itself (null references in managed code, the faults the debugger's data access library takes on purpose), and
    /// with JavaScriptCore's handler in front such a fault ended the process ("stack smashing detected", or a crash
    /// inside libjavascriptcoregtk: LINQPad at its first query). The page's scripts run in WebKit's web process, not
    /// here, so this process's JavaScriptCore needs neither: its options turn them off, unless the environment sets them.
    /// </summary>
    private static void KeepJavaScriptCoreOffSignals()
    {
        try
        {
            SetEnv("JSC_useWasmFaultSignalHandler", "0", 0);
            SetEnv("JSC_usePollingTraps", "1", 0);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    /// <summary>The file names WebKitGTK 4.1 is loaded from.</summary>
    internal static readonly string[] WebKitLibraries = ["libwebkit2gtk-4.1.so.0", "libwebkit2gtk-4.1.so"];

    /// <summary>
    /// The reason given when WebKitGTK is not installed (WebView2's <c>WebView2RuntimeNotFoundException</c>): it names
    /// the packages (docs/WEBVIEW.md, "Linux: installing WebKitGTK").
    /// </summary>
    internal const string NotInstalled = "WPF NT: WebView2 needs WebKitGTK 4.1 (libwebkit2gtk-4.1.so.0), which is not installed. Install it with your package manager: 'sudo apt install libwebkit2gtk-4.1-0' (Debian, Ubuntu), 'sudo dnf install webkit2gtk4.1' (Fedora), 'sudo pacman -S webkit2gtk-4.1' (Arch).";

    /// <summary>Gets <see cref="NotInstalled"/> when none of <paramref name="names"/> loads, else null (loads nothing else).</summary>
    internal static string? FindWebKit(string[] names, out nint webkit) => TryOpen(out webkit, names) ? null : NotInstalled;

    private static string? Load()
    {
        KeepJavaScriptCoreOffSignals();
        if (FindWebKit(WebKitLibraries, out nint webkit) is { } missing)
        {
            return missing;
        }

        if (!TryOpen(out nint gtk, "libgtk-3.so.0") || !TryOpen(out nint gdk, "libgdk-3.so.0") || !TryOpen(out nint glib, "libglib-2.0.so.0")
            || !TryOpen(out nint gobject, "libgobject-2.0.so.0") || !TryOpen(out nint gio, "libgio-2.0.so.0") || !TryOpen(out nint cairo, "libcairo.so.2")
            || !TryOpen(out nint soup, "libsoup-3.0.so.0") || !TryOpen(out nint jsc, "libjavascriptcoregtk-4.1.so.0"))
        {
            return "WPF NT: WebKitGTK's dependencies (GTK 3, libsoup 3, JavaScriptCore) are missing.";
        }

        try
        {
            g_free = (delegate* unmanaged<nint, void>)Get(glib, "g_free");
            g_malloc = (delegate* unmanaged<nuint, nint>)Get(glib, "g_malloc");
            g_strdup = (delegate* unmanaged<byte*, nint>)Get(glib, "g_strdup");
            g_getenv = (delegate* unmanaged<byte*, byte*>)Get(glib, "g_getenv");
            g_idle_add_full = (delegate* unmanaged<int, delegate* unmanaged<nint, int>, nint, nint, uint>)Get(glib, "g_idle_add_full");
            g_error_new_literal = (delegate* unmanaged<uint, int, byte*, nint>)Get(glib, "g_error_new_literal");
            g_error_free = (delegate* unmanaged<nint, void>)Get(glib, "g_error_free");
            g_list_free = (delegate* unmanaged<nint, void>)Get(glib, "g_list_free");
            g_quark_from_string = (delegate* unmanaged<byte*, uint>)Get(glib, "g_quark_from_string");
            g_quark_to_string = (delegate* unmanaged<uint, byte*>)Get(glib, "g_quark_to_string");
            g_date_time_new_from_unix_utc = (delegate* unmanaged<long, nint>)Get(glib, "g_date_time_new_from_unix_utc");
            g_date_time_to_unix = (delegate* unmanaged<nint, long>)Get(glib, "g_date_time_to_unix");
            g_date_time_unref = (delegate* unmanaged<nint, void>)Get(glib, "g_date_time_unref");
            g_signal_connect_data = (delegate* unmanaged<nint, byte*, nint, nint, nint, int, ulong>)Get(gobject, "g_signal_connect_data");
            g_object_ref = (delegate* unmanaged<nint, nint>)Get(gobject, "g_object_ref");
            g_object_unref = (delegate* unmanaged<nint, void>)Get(gobject, "g_object_unref");
            g_object_new_with_properties = (delegate* unmanaged<nuint, uint, byte**, GValue*, nint>)Get(gobject, "g_object_new_with_properties");
            g_value_init = (delegate* unmanaged<GValue*, nuint, GValue*>)Get(gobject, "g_value_init");
            g_value_set_string = (delegate* unmanaged<GValue*, byte*, void>)Get(gobject, "g_value_set_string");
            g_value_set_object = (delegate* unmanaged<GValue*, nint, void>)Get(gobject, "g_value_set_object");
            g_value_unset = (delegate* unmanaged<GValue*, void>)Get(gobject, "g_value_unset");
            g_type_check_instance_is_a = (delegate* unmanaged<nint, nuint, int>)Get(gobject, "g_type_check_instance_is_a");
            g_type_register_static_simple = (delegate* unmanaged<nuint, byte*, uint, nint, uint, nint, int, nuint>)Get(gobject, "g_type_register_static_simple");
            g_type_query = (delegate* unmanaged<nuint, GTypeQuery*, void>)Get(gobject, "g_type_query");
            g_type_class_ref = (delegate* unmanaged<nuint, nint>)Get(gobject, "g_type_class_ref");
            g_log_set_handler = (delegate* unmanaged<byte*, int, delegate* unmanaged<byte*, int, byte*, nint, void>, nint, uint>)Get(glib, "g_log_set_handler");
            g_log_remove_handler = (delegate* unmanaged<byte*, uint, void>)Get(glib, "g_log_remove_handler");
            g_memory_input_stream_new_from_data = (delegate* unmanaged<nint, nint, nint, nint>)Get(gio, "g_memory_input_stream_new_from_data");
            g_input_stream_read_all = (delegate* unmanaged<nint, byte*, nuint, nuint*, nint, nint*, int>)Get(gio, "g_input_stream_read_all");

            gtk_init_check = (delegate* unmanaged<nint, nint, int>)Get(gtk, "gtk_init_check");
            gdk_error_trap_push = (delegate* unmanaged<void>)Get(gdk, "gdk_error_trap_push");
            gtk_main = (delegate* unmanaged<void>)Get(gtk, "gtk_main");
            gtk_offscreen_window_get_type = (delegate* unmanaged<nuint>)Get(gtk, "gtk_offscreen_window_get_type");
            gtk_window_get_type = (delegate* unmanaged<nuint>)Get(gtk, "gtk_window_get_type");
            gtk_widget_get_toplevel = (delegate* unmanaged<nint, nint>)Get(gtk, "gtk_widget_get_toplevel");
            gtk_widget_get_mapped = (delegate* unmanaged<nint, int>)Get(gtk, "gtk_widget_get_mapped");
            gdk_offscreen_window_get_surface = (delegate* unmanaged<nint, nint>)Get(gdk, "gdk_offscreen_window_get_surface");
            gtk_container_add = (delegate* unmanaged<nint, nint, void>)Get(gtk, "gtk_container_add");
            gtk_widget_show_all = (delegate* unmanaged<nint, void>)Get(gtk, "gtk_widget_show_all");
            gtk_widget_hide = (delegate* unmanaged<nint, void>)Get(gtk, "gtk_widget_hide");
            gtk_widget_set_size_request = (delegate* unmanaged<nint, int, int, void>)Get(gtk, "gtk_widget_set_size_request");
            gtk_window_resize = (delegate* unmanaged<nint, int, int, void>)Get(gtk, "gtk_window_resize");
            gtk_settings_get_default = (delegate* unmanaged<nint>)Get(gtk, "gtk_settings_get_default");
            gtk_settings_set_long_property = (delegate* unmanaged<nint, byte*, nint, byte*, void>)Get(gtk, "gtk_settings_set_long_property");
            gtk_widget_get_window = (delegate* unmanaged<nint, nint>)Get(gtk, "gtk_widget_get_window");
            gtk_widget_grab_focus = (delegate* unmanaged<nint, void>)Get(gtk, "gtk_widget_grab_focus");
            gtk_widget_destroy = (delegate* unmanaged<nint, void>)Get(gtk, "gtk_widget_destroy");
            gtk_main_do_event = (delegate* unmanaged<nint, void>)Get(gtk, "gtk_main_do_event");
            gdk_event_new = (delegate* unmanaged<int, nint>)Get(gdk, "gdk_event_new");
            gdk_event_free = (delegate* unmanaged<nint, void>)Get(gdk, "gdk_event_free");
            gdk_event_set_device = (delegate* unmanaged<nint, nint, void>)Get(gdk, "gdk_event_set_device");
            gdk_event_set_source_device = (delegate* unmanaged<nint, nint, void>)Get(gdk, "gdk_event_set_source_device");
            gdk_display_get_default = (delegate* unmanaged<nint>)Get(gdk, "gdk_display_get_default");
            gdk_display_get_default_seat = (delegate* unmanaged<nint, nint>)Get(gdk, "gdk_display_get_default_seat");
            gdk_seat_get_pointer = (delegate* unmanaged<nint, nint>)Get(gdk, "gdk_seat_get_pointer");
            gdk_seat_get_keyboard = (delegate* unmanaged<nint, nint>)Get(gdk, "gdk_seat_get_keyboard");
            gdk_keymap_get_for_display = (delegate* unmanaged<nint, nint>)Get(gdk, "gdk_keymap_get_for_display");
            gdk_keymap_get_entries_for_keyval = (delegate* unmanaged<nint, uint, nint*, int*, int>)Get(gdk, "gdk_keymap_get_entries_for_keyval");
            gdk_unicode_to_keyval = (delegate* unmanaged<uint, uint>)Get(gdk, "gdk_unicode_to_keyval");
            gdk_keyval_from_name = (delegate* unmanaged<byte*, uint>)Get(gdk, "gdk_keyval_from_name");

            cairo_image_surface_create_for_data = (delegate* unmanaged<nint, int, int, int, int, nint>)Get(cairo, "cairo_image_surface_create_for_data");
            cairo_create = (delegate* unmanaged<nint, nint>)Get(cairo, "cairo_create");
            cairo_destroy = (delegate* unmanaged<nint, void>)Get(cairo, "cairo_destroy");
            cairo_set_source_surface = (delegate* unmanaged<nint, nint, double, double, void>)Get(cairo, "cairo_set_source_surface");
            cairo_set_operator = (delegate* unmanaged<nint, int, void>)Get(cairo, "cairo_set_operator");
            cairo_rectangle = (delegate* unmanaged<nint, double, double, double, double, void>)Get(cairo, "cairo_rectangle");
            cairo_clip = (delegate* unmanaged<nint, void>)Get(cairo, "cairo_clip");
            cairo_paint = (delegate* unmanaged<nint, void>)Get(cairo, "cairo_paint");
            cairo_surface_flush = (delegate* unmanaged<nint, void>)Get(cairo, "cairo_surface_flush");
            cairo_surface_destroy = (delegate* unmanaged<nint, void>)Get(cairo, "cairo_surface_destroy");
            cairo_surface_write_to_png_stream = (delegate* unmanaged<nint, delegate* unmanaged<nint, byte*, uint, int>, nint, int>)Get(cairo, "cairo_surface_write_to_png_stream");

            soup_message_headers_new = (delegate* unmanaged<int, nint>)Get(soup, "soup_message_headers_new");
            soup_message_headers_append = (delegate* unmanaged<nint, byte*, byte*, void>)Get(soup, "soup_message_headers_append");
            soup_message_headers_foreach = (delegate* unmanaged<nint, delegate* unmanaged<byte*, byte*, nint, void>, nint, void>)Get(soup, "soup_message_headers_foreach");
            soup_cookie_new = (delegate* unmanaged<byte*, byte*, byte*, byte*, int, nint>)Get(soup, "soup_cookie_new");
            soup_cookie_get_name = (delegate* unmanaged<nint, byte*>)Get(soup, "soup_cookie_get_name");
            soup_cookie_get_value = (delegate* unmanaged<nint, byte*>)Get(soup, "soup_cookie_get_value");
            soup_cookie_get_domain = (delegate* unmanaged<nint, byte*>)Get(soup, "soup_cookie_get_domain");
            soup_cookie_get_path = (delegate* unmanaged<nint, byte*>)Get(soup, "soup_cookie_get_path");
            soup_cookie_get_expires = (delegate* unmanaged<nint, nint>)Get(soup, "soup_cookie_get_expires");
            soup_cookie_get_http_only = (delegate* unmanaged<nint, int>)Get(soup, "soup_cookie_get_http_only");
            soup_cookie_get_secure = (delegate* unmanaged<nint, int>)Get(soup, "soup_cookie_get_secure");
            soup_cookie_get_same_site_policy = (delegate* unmanaged<nint, int>)Get(soup, "soup_cookie_get_same_site_policy");
            soup_cookie_set_expires = (delegate* unmanaged<nint, nint, void>)Get(soup, "soup_cookie_set_expires");
            soup_cookie_set_http_only = (delegate* unmanaged<nint, int, void>)Get(soup, "soup_cookie_set_http_only");
            soup_cookie_set_secure = (delegate* unmanaged<nint, int, void>)Get(soup, "soup_cookie_set_secure");
            soup_cookie_set_same_site_policy = (delegate* unmanaged<nint, int, void>)Get(soup, "soup_cookie_set_same_site_policy");
            soup_cookie_free = (delegate* unmanaged<nint, void>)Get(soup, "soup_cookie_free");

            jsc_value_to_string = (delegate* unmanaged<nint, byte*>)Get(jsc, "jsc_value_to_string");
            jsc_value_to_json = (delegate* unmanaged<nint, uint, byte*>)Get(jsc, "jsc_value_to_json");
            jsc_value_is_undefined = (delegate* unmanaged<nint, int>)Get(jsc, "jsc_value_is_undefined");

            webkit_get_major_version = (delegate* unmanaged<uint>)Get(webkit, "webkit_get_major_version");
            webkit_get_minor_version = (delegate* unmanaged<uint>)Get(webkit, "webkit_get_minor_version");
            webkit_get_micro_version = (delegate* unmanaged<uint>)Get(webkit, "webkit_get_micro_version");
            if (webkit_get_major_version() < 2 || (webkit_get_major_version() == 2 && webkit_get_minor_version() < 40))
            {
                return $"WPF NT: WebView2 needs WebKitGTK 2.40 or later; {webkit_get_major_version()}.{webkit_get_minor_version()} is installed.";
            }

            webkit_web_view_get_type = (delegate* unmanaged<nuint>)Get(webkit, "webkit_web_view_get_type");
            webkit_website_data_manager_get_type = (delegate* unmanaged<nuint>)Get(webkit, "webkit_website_data_manager_get_type");
            webkit_website_data_manager_new_ephemeral = (delegate* unmanaged<nint>)Get(webkit, "webkit_website_data_manager_new_ephemeral");
            webkit_web_context_new_with_website_data_manager = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_web_context_new_with_website_data_manager");
            webkit_web_context_get_website_data_manager = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_web_context_get_website_data_manager");
            webkit_web_context_set_sandbox_enabled = (delegate* unmanaged<nint, int, void>)Get(webkit, "webkit_web_context_set_sandbox_enabled");
            webkit_web_context_register_uri_scheme = (delegate* unmanaged<nint, byte*, delegate* unmanaged<nint, nint, void>, nint, nint, void>)Get(webkit, "webkit_web_context_register_uri_scheme");
            webkit_web_context_get_security_manager = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_web_context_get_security_manager");
            webkit_security_manager_register_uri_scheme_as_secure = (delegate* unmanaged<nint, byte*, void>)Get(webkit, "webkit_security_manager_register_uri_scheme_as_secure");
            webkit_security_manager_register_uri_scheme_as_cors_enabled = (delegate* unmanaged<nint, byte*, void>)Get(webkit, "webkit_security_manager_register_uri_scheme_as_cors_enabled");
            webkit_web_context_set_preferred_languages = (delegate* unmanaged<nint, byte**, void>)Get(webkit, "webkit_web_context_set_preferred_languages");
            webkit_web_context_get_cookie_manager = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_web_context_get_cookie_manager");
            webkit_cookie_manager_set_persistent_storage = (delegate* unmanaged<nint, byte*, int, void>)Get(webkit, "webkit_cookie_manager_set_persistent_storage");
            webkit_cookie_manager_get_cookies = (delegate* unmanaged<nint, byte*, nint, delegate* unmanaged<nint, nint, nint, void>, nint, void>)Get(webkit, "webkit_cookie_manager_get_cookies");
            webkit_cookie_manager_get_cookies_finish = (delegate* unmanaged<nint, nint, nint*, nint>)Get(webkit, "webkit_cookie_manager_get_cookies_finish");
            webkit_cookie_manager_get_all_cookies = (delegate* unmanaged<nint, nint, delegate* unmanaged<nint, nint, nint, void>, nint, void>)TryGet(webkit, "webkit_cookie_manager_get_all_cookies");
            webkit_cookie_manager_get_all_cookies_finish = (delegate* unmanaged<nint, nint, nint*, nint>)TryGet(webkit, "webkit_cookie_manager_get_all_cookies_finish");
            webkit_cookie_manager_add_cookie = (delegate* unmanaged<nint, nint, nint, delegate* unmanaged<nint, nint, nint, void>, nint, void>)Get(webkit, "webkit_cookie_manager_add_cookie");
            webkit_cookie_manager_add_cookie_finish = (delegate* unmanaged<nint, nint, nint*, int>)Get(webkit, "webkit_cookie_manager_add_cookie_finish");
            webkit_cookie_manager_delete_cookie = (delegate* unmanaged<nint, nint, nint, delegate* unmanaged<nint, nint, nint, void>, nint, void>)Get(webkit, "webkit_cookie_manager_delete_cookie");
            webkit_cookie_manager_delete_cookie_finish = (delegate* unmanaged<nint, nint, nint*, int>)Get(webkit, "webkit_cookie_manager_delete_cookie_finish");
            webkit_website_data_manager_clear = (delegate* unmanaged<nint, int, long, nint, delegate* unmanaged<nint, nint, nint, void>, nint, void>)Get(webkit, "webkit_website_data_manager_clear");
            webkit_website_data_manager_clear_finish = (delegate* unmanaged<nint, nint, nint*, int>)Get(webkit, "webkit_website_data_manager_clear_finish");
            webkit_user_content_manager_new = (delegate* unmanaged<nint>)Get(webkit, "webkit_user_content_manager_new");
            webkit_user_content_manager_register_script_message_handler = (delegate* unmanaged<nint, byte*, int>)Get(webkit, "webkit_user_content_manager_register_script_message_handler");
            webkit_user_content_manager_add_script = (delegate* unmanaged<nint, nint, void>)Get(webkit, "webkit_user_content_manager_add_script");
            webkit_user_content_manager_remove_script = (delegate* unmanaged<nint, nint, void>)Get(webkit, "webkit_user_content_manager_remove_script");
            webkit_user_script_new = (delegate* unmanaged<byte*, int, int, nint, nint, nint>)Get(webkit, "webkit_user_script_new");
            webkit_user_script_unref = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_user_script_unref");
            webkit_javascript_result_get_js_value = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_javascript_result_get_js_value");
            webkit_web_view_load_uri = (delegate* unmanaged<nint, byte*, void>)Get(webkit, "webkit_web_view_load_uri");
            webkit_web_view_load_html = (delegate* unmanaged<nint, byte*, byte*, void>)Get(webkit, "webkit_web_view_load_html");
            webkit_web_view_reload = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_web_view_reload");
            webkit_web_view_stop_loading = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_web_view_stop_loading");
            webkit_web_view_go_back = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_web_view_go_back");
            webkit_web_view_go_forward = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_web_view_go_forward");
            webkit_web_view_can_go_back = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_web_view_can_go_back");
            webkit_web_view_can_go_forward = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_web_view_can_go_forward");
            webkit_web_view_get_uri = (delegate* unmanaged<nint, byte*>)Get(webkit, "webkit_web_view_get_uri");
            webkit_web_view_get_title = (delegate* unmanaged<nint, byte*>)Get(webkit, "webkit_web_view_get_title");
            webkit_web_view_evaluate_javascript = (delegate* unmanaged<nint, byte*, nint, byte*, byte*, nint, delegate* unmanaged<nint, nint, nint, void>, nint, void>)Get(webkit, "webkit_web_view_evaluate_javascript");
            webkit_web_view_evaluate_javascript_finish = (delegate* unmanaged<nint, nint, nint*, nint>)Get(webkit, "webkit_web_view_evaluate_javascript_finish");
            webkit_web_view_get_settings = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_web_view_get_settings");
            webkit_settings_set_enable_javascript = (delegate* unmanaged<nint, int, void>)Get(webkit, "webkit_settings_set_enable_javascript");
            webkit_settings_set_enable_developer_extras = (delegate* unmanaged<nint, int, void>)Get(webkit, "webkit_settings_set_enable_developer_extras");
            webkit_settings_get_enable_developer_extras = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_settings_get_enable_developer_extras");
            webkit_settings_set_enable_media_stream = (delegate* unmanaged<nint, int, void>)Get(webkit, "webkit_settings_set_enable_media_stream");
            webkit_settings_set_user_agent = (delegate* unmanaged<nint, byte*, void>)Get(webkit, "webkit_settings_set_user_agent");
            webkit_settings_get_user_agent = (delegate* unmanaged<nint, byte*>)Get(webkit, "webkit_settings_get_user_agent");
            webkit_web_view_set_zoom_level = (delegate* unmanaged<nint, double, void>)Get(webkit, "webkit_web_view_set_zoom_level");
            webkit_web_view_set_background_color = (delegate* unmanaged<nint, GdkRGBA*, void>)Get(webkit, "webkit_web_view_set_background_color");
            webkit_web_view_get_inspector = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_web_view_get_inspector");
            webkit_web_inspector_show = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_web_inspector_show");
            webkit_web_inspector_get_web_view = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_web_inspector_get_web_view");
            webkit_web_inspector_is_attached = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_web_inspector_is_attached");
            webkit_web_inspector_detach = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_web_inspector_detach");
            webkit_web_view_get_main_resource = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_web_view_get_main_resource");
            webkit_web_resource_get_response = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_web_resource_get_response");
            webkit_uri_response_get_status_code = (delegate* unmanaged<nint, uint>)Get(webkit, "webkit_uri_response_get_status_code");
            webkit_web_view_get_back_forward_list = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_web_view_get_back_forward_list");
            webkit_policy_decision_use = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_policy_decision_use");
            webkit_policy_decision_ignore = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_policy_decision_ignore");
            webkit_navigation_policy_decision_get_navigation_action = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_navigation_policy_decision_get_navigation_action");
            webkit_navigation_action_get_request = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_navigation_action_get_request");
            webkit_navigation_action_is_user_gesture = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_navigation_action_is_user_gesture");
            webkit_navigation_action_is_redirect = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_navigation_action_is_redirect");
            webkit_navigation_action_get_frame_name = (delegate* unmanaged<nint, byte*>)TryGet(webkit, "webkit_navigation_action_get_frame_name");
            webkit_uri_request_get_uri = (delegate* unmanaged<nint, byte*>)Get(webkit, "webkit_uri_request_get_uri");
            webkit_uri_request_get_http_method = (delegate* unmanaged<nint, byte*>)Get(webkit, "webkit_uri_request_get_http_method");
            webkit_uri_request_get_http_headers = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_uri_request_get_http_headers");
            webkit_uri_scheme_request_get_uri = (delegate* unmanaged<nint, byte*>)Get(webkit, "webkit_uri_scheme_request_get_uri");
            webkit_uri_scheme_request_get_http_method = (delegate* unmanaged<nint, byte*>)Get(webkit, "webkit_uri_scheme_request_get_http_method");
            webkit_uri_scheme_request_get_http_headers = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_uri_scheme_request_get_http_headers");
            webkit_uri_scheme_request_get_http_body = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_uri_scheme_request_get_http_body");
            webkit_uri_scheme_request_get_web_view = (delegate* unmanaged<nint, nint>)Get(webkit, "webkit_uri_scheme_request_get_web_view");
            webkit_uri_scheme_request_finish_error = (delegate* unmanaged<nint, nint, void>)Get(webkit, "webkit_uri_scheme_request_finish_error");
            webkit_uri_scheme_response_new = (delegate* unmanaged<nint, long, nint>)Get(webkit, "webkit_uri_scheme_response_new");
            webkit_uri_scheme_response_set_status = (delegate* unmanaged<nint, uint, byte*, void>)Get(webkit, "webkit_uri_scheme_response_set_status");
            webkit_uri_scheme_response_set_content_type = (delegate* unmanaged<nint, byte*, void>)Get(webkit, "webkit_uri_scheme_response_set_content_type");
            webkit_uri_scheme_response_set_http_headers = (delegate* unmanaged<nint, nint, void>)Get(webkit, "webkit_uri_scheme_response_set_http_headers");
            webkit_uri_scheme_request_finish_with_response = (delegate* unmanaged<nint, nint, void>)Get(webkit, "webkit_uri_scheme_request_finish_with_response");
            webkit_permission_request_allow = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_permission_request_allow");
            webkit_permission_request_deny = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_permission_request_deny");
            webkit_geolocation_permission_request_get_type = (delegate* unmanaged<nuint>)Get(webkit, "webkit_geolocation_permission_request_get_type");
            webkit_notification_permission_request_get_type = (delegate* unmanaged<nuint>)Get(webkit, "webkit_notification_permission_request_get_type");
            webkit_user_media_permission_request_get_type = (delegate* unmanaged<nuint>)Get(webkit, "webkit_user_media_permission_request_get_type");
            webkit_user_media_permission_is_for_audio_device = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_user_media_permission_is_for_audio_device");
            webkit_user_media_permission_is_for_video_device = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_user_media_permission_is_for_video_device");
            webkit_clipboard_permission_request_get_type = (delegate* unmanaged<nuint>)TryGet(webkit, "webkit_clipboard_permission_request_get_type");
            webkit_authentication_request_get_host = (delegate* unmanaged<nint, byte*>)Get(webkit, "webkit_authentication_request_get_host");
            webkit_authentication_request_get_port = (delegate* unmanaged<nint, uint>)Get(webkit, "webkit_authentication_request_get_port");
            webkit_authentication_request_get_realm = (delegate* unmanaged<nint, byte*>)Get(webkit, "webkit_authentication_request_get_realm");
            webkit_authentication_request_get_scheme = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_authentication_request_get_scheme");
            webkit_authentication_request_is_for_proxy = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_authentication_request_is_for_proxy");
            webkit_authentication_request_authenticate = (delegate* unmanaged<nint, nint, void>)Get(webkit, "webkit_authentication_request_authenticate");
            webkit_authentication_request_cancel = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_authentication_request_cancel");
            webkit_authentication_request_get_security_origin = (delegate* unmanaged<nint, nint>)TryGet(webkit, "webkit_authentication_request_get_security_origin");
            webkit_security_origin_to_string = (delegate* unmanaged<nint, byte*>)TryGet(webkit, "webkit_security_origin_to_string");
            webkit_security_origin_unref = (delegate* unmanaged<nint, void>)TryGet(webkit, "webkit_security_origin_unref");
            webkit_credential_new = (delegate* unmanaged<byte*, byte*, int, nint>)Get(webkit, "webkit_credential_new");
            webkit_credential_free = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_credential_free");
            webkit_hit_test_result_context_is_link = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_hit_test_result_context_is_link");
            webkit_hit_test_result_context_is_editable = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_hit_test_result_context_is_editable");
            webkit_hit_test_result_get_link_uri = (delegate* unmanaged<nint, byte*>)Get(webkit, "webkit_hit_test_result_get_link_uri");
            webkit_option_menu_get_n_items = (delegate* unmanaged<nint, uint>)Get(webkit, "webkit_option_menu_get_n_items");
            webkit_option_menu_get_item = (delegate* unmanaged<nint, uint, nint>)Get(webkit, "webkit_option_menu_get_item");
            webkit_option_menu_item_get_label = (delegate* unmanaged<nint, byte*>)Get(webkit, "webkit_option_menu_item_get_label");
            webkit_option_menu_item_is_enabled = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_option_menu_item_is_enabled");
            webkit_option_menu_item_is_selected = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_option_menu_item_is_selected");
            webkit_option_menu_item_is_group_label = (delegate* unmanaged<nint, int>)Get(webkit, "webkit_option_menu_item_is_group_label");
            webkit_option_menu_activate_item = (delegate* unmanaged<nint, uint, void>)Get(webkit, "webkit_option_menu_activate_item");
            webkit_option_menu_close = (delegate* unmanaged<nint, void>)Get(webkit, "webkit_option_menu_close");
            return null;
        }
        catch (EntryPointNotFoundException e)
        {
            return "WPF NT: the installed WebKitGTK lacks a function WebView2 needs (" + e.Message + ").";
        }
    }

    /// <summary>Gets the installed WebKitGTK version, after <see cref="EnsureLoaded"/>.</summary>
    internal static string VersionString => $"{webkit_get_major_version()}.{webkit_get_minor_version()}.{webkit_get_micro_version()}";

    private static bool TryOpen(out nint handle, params string[] names)
    {
        foreach (string name in names)
        {
            if (NativeLibrary.TryLoad(name, out handle))
            {
                return true;
            }
        }

        handle = 0;
        return false;
    }

    private static nint Get(nint library, string name)
        => NativeLibrary.TryGetExport(library, name, out nint address) ? address : throw new EntryPointNotFoundException(name);

    private static nint TryGet(nint library, string name)
        => NativeLibrary.TryGetExport(library, name, out nint address) ? address : 0;

    /// <summary>A NUL-terminated UTF-8 copy of a string, for the duration of a call.</summary>
    internal static byte[] Utf8(string? text) => text is null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(text + "\0");

    /// <summary>Reads a NUL-terminated UTF-8 string (not freed).</summary>
    internal static string? FromUtf8(byte* text) => text is null ? null : Marshal.PtrToStringUTF8((nint)text);

    /// <summary>Reads a NUL-terminated UTF-8 string and frees it with g_free.</summary>
    internal static string? TakeUtf8(byte* text)
    {
        if (text is null)
        {
            return null;
        }

        string? value = Marshal.PtrToStringUTF8((nint)text);
        g_free((nint)text);
        return value;
    }

    /// <summary>Reads a GError's message and frees it.</summary>
    internal static string TakeError(nint error)
    {
        if (error == 0)
        {
            return "unknown error";
        }

        // GError: GQuark domain; gint code; gchar *message.
        string message = Marshal.PtrToStringUTF8(*(nint*)(error + 8)) ?? "error";
        g_error_free(error);
        return message;
    }

    /// <summary>Reads a GError's code (without freeing it).</summary>
    internal static int ErrorCode(nint error) => error == 0 ? 0 : *(int*)(error + 4);

    /// <summary>Reads a GError's domain name (without freeing it).</summary>
    internal static uint ErrorDomain(nint error) => error == 0 ? 0 : *(uint*)error;
}

/// <summary>GLib's <c>GValue</c>: a type and two 64-bit data words.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GValue
{
    public nuint Type;
    public ulong Data0;
    public ulong Data1;
}

/// <summary>GObject's <c>GTypeQuery</c>: the sizes of a type's class and instance structures.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct GTypeQuery
{
    public nuint Type;
    public byte* TypeName;
    public uint ClassSize;
    public uint InstanceSize;
}

/// <summary>GDK's <c>GdkRGBA</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GdkRGBA
{
    public double Red;
    public double Green;
    public double Blue;
    public double Alpha;
}
