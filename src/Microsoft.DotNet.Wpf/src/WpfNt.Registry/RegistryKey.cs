// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using Microsoft.Win32.SafeHandles;

namespace Microsoft.Win32
{
    /// <summary>Provides <see cref="RegistryKey"/> objects that represent the root keys of the registry (WPF NT: the emulated registry, see RegistryStore).</summary>
    public static class Registry
    {
        /// <summary>The HKEY_CURRENT_USER base key.</summary>
        public static readonly RegistryKey CurrentUser = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);

        /// <summary>The HKEY_LOCAL_MACHINE base key.</summary>
        public static readonly RegistryKey LocalMachine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Default);

        /// <summary>The HKEY_CLASSES_ROOT base key.</summary>
        public static readonly RegistryKey ClassesRoot = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Default);

        /// <summary>The HKEY_USERS base key.</summary>
        public static readonly RegistryKey Users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Default);

        /// <summary>The HKEY_PERFORMANCE_DATA base key.</summary>
        public static readonly RegistryKey PerformanceData = RegistryKey.OpenBaseKey(RegistryHive.PerformanceData, RegistryView.Default);

        /// <summary>The HKEY_CURRENT_CONFIG base key.</summary>
        public static readonly RegistryKey CurrentConfig = RegistryKey.OpenBaseKey(RegistryHive.CurrentConfig, RegistryView.Default);

        /// <summary>Retrieves the value associated with the specified name, in the specified registry key.</summary>
        /// <returns>null when the key does not exist, <paramref name="defaultValue"/> when the value does not.</returns>
        public static object? GetValue(string keyName, string? valueName, object? defaultValue)
        {
            (RegistryKey root, string subKey) = Parse(keyName);
            using RegistryKey? key = root.OpenSubKey(subKey);
            return key?.GetValue(valueName, defaultValue);
        }

        /// <summary>Sets the specified name/value pair on the specified registry key, creating the key when it does not exist.</summary>
        public static void SetValue(string keyName, string? valueName, object value) => SetValue(keyName, valueName, value, RegistryValueKind.Unknown);

        /// <summary>Sets the name/value pair on the specified registry key, using the specified registry data type.</summary>
        public static void SetValue(string keyName, string? valueName, object value, RegistryValueKind valueKind)
        {
            (RegistryKey root, string subKey) = Parse(keyName);
            using RegistryKey key = root.CreateSubKey(subKey);
            key.SetValue(valueName, value, valueKind);
        }

        private static (RegistryKey Root, string SubKey) Parse(string keyName)
        {
            ArgumentNullException.ThrowIfNull(keyName);
            int slash = keyName.IndexOf('\\');
            string root = slash < 0 ? keyName : keyName.Substring(0, slash);
            string rest = slash < 0 ? string.Empty : keyName.Substring(slash + 1);
            RegistryKey? key = root.ToUpperInvariant() switch
            {
                "HKEY_CURRENT_USER" or "HKCU" => CurrentUser,
                "HKEY_LOCAL_MACHINE" or "HKLM" => LocalMachine,
                "HKEY_CLASSES_ROOT" or "HKCR" => ClassesRoot,
                "HKEY_USERS" or "HKU" => Users,
                "HKEY_PERFORMANCE_DATA" => PerformanceData,
                "HKEY_CURRENT_CONFIG" or "HKCC" => CurrentConfig,
                _ => null,
            };
            return key is null ? throw new ArgumentException($"Registry key name must start with a valid base key name: {keyName}", nameof(keyName)) : (key, rest);
        }
    }

    /// <summary>Represents a key-level node in the registry (WPF NT: the emulated registry, see RegistryStore).</summary>
    public sealed class RegistryKey : MarshalByRefObject, IDisposable
    {
        private static long s_nextHandle = 0x1000;
        private readonly bool _writable;
        private readonly bool _volatile;
        private readonly long _handle;
        private bool _closed;

        private RegistryKey(string name, bool writable, bool isVolatile, RegistryView view, bool isRoot)
        {
            Name = name;
            _writable = writable;
            _volatile = isVolatile;
            View = view;
            IsRoot = isRoot;
            _handle = System.Threading.Interlocked.Add(ref s_nextHandle, 4);
        }

        /// <summary>Gets the name of the key.</summary>
        public string Name { get; }

        /// <summary>Gets the view that was used to create the registry key.</summary>
        public RegistryView View { get; }

        /// <summary>Gets a handle of the key (WPF NT: an identifier of the emulated key, not an operating system handle).</summary>
        public SafeRegistryHandle Handle
        {
            get
            {
                EnsureOpen();
                return new SafeRegistryHandle(new IntPtr(_handle), ownsHandle: false);
            }
        }

        /// <summary>Gets the number of subkeys of the current key.</summary>
        public int SubKeyCount => GetSubKeyNames().Length;

        /// <summary>Gets the count of values in the key.</summary>
        public int ValueCount => GetValueNames().Length;

        private bool IsRoot { get; }

        /// <summary>Opens a new RegistryKey that represents the requested key with the specified view.</summary>
        public static RegistryKey OpenBaseKey(RegistryHive hKey, RegistryView view)
        {
            string name = hKey switch
            {
                RegistryHive.ClassesRoot => "HKEY_CLASSES_ROOT",
                RegistryHive.CurrentUser => "HKEY_CURRENT_USER",
                RegistryHive.LocalMachine => "HKEY_LOCAL_MACHINE",
                RegistryHive.Users => "HKEY_USERS",
                RegistryHive.PerformanceData => "HKEY_PERFORMANCE_DATA",
                RegistryHive.CurrentConfig => "HKEY_CURRENT_CONFIG",
                _ => throw new ArgumentException("Registry HKEY was out of the legal range.", nameof(hKey)),
            };
            if (view is not (RegistryView.Default or RegistryView.Registry32 or RegistryView.Registry64))
            {
                throw new ArgumentException("Registry view is invalid.", nameof(view));
            }

            return new RegistryKey(name, writable: true, isVolatile: false, view, isRoot: true);
        }

        /// <summary>Opens a new RegistryKey that represents the requested key on a remote machine (not available: there is no remote registry).</summary>
        public static RegistryKey OpenRemoteBaseKey(RegistryHive hKey, string machineName) => OpenRemoteBaseKey(hKey, machineName, RegistryView.Default);

        /// <summary>Opens a new RegistryKey that represents the requested key on a remote machine (not available: there is no remote registry).</summary>
        public static RegistryKey OpenRemoteBaseKey(RegistryHive hKey, string machineName, RegistryView view)
        {
            ArgumentNullException.ThrowIfNull(machineName);
            if (string.IsNullOrEmpty(machineName) || string.Equals(machineName, Environment.MachineName, StringComparison.OrdinalIgnoreCase) || machineName == ".")
            {
                return OpenBaseKey(hKey, view);
            }

            throw new IOException($"The network path was not found: {machineName} (WPF NT has no remote registry).");
        }

        /// <summary>Creates a registry key from a specified handle (not available in WPF NT's registry).</summary>
        public static RegistryKey FromHandle(SafeRegistryHandle handle) => FromHandle(handle, RegistryView.Default);

        /// <summary>Creates a registry key from a specified handle (not available in WPF NT's registry).</summary>
        public static RegistryKey FromHandle(SafeRegistryHandle handle, RegistryView view)
        {
            ArgumentNullException.ThrowIfNull(handle);
            throw new PlatformNotSupportedException("WPF NT's registry has no operating system handles.");
        }

        /// <summary>Retrieves a subkey as read-only.</summary>
        public RegistryKey? OpenSubKey(string name) => OpenSubKey(name, false);

        /// <summary>Retrieves a specified subkey, and specifies whether write access is to be applied to the key.</summary>
        public RegistryKey? OpenSubKey(string name, bool writable)
        {
            ArgumentNullException.ThrowIfNull(name);
            EnsureOpen();
            string path = Combine(name);
            lock (RegistryStore.Lock)
            {
                RegistryStore.Node? node = RegistryStore.Find(path);
                if (node is null && !RegistryDefaults.KeyExists(path))
                {
                    return null;
                }

                return new RegistryKey(Display(path, node), writable, node?.IsVolatile ?? false, View, isRoot: false);
            }
        }

        /// <summary>Retrieves the specified subkey for read or read/write access.</summary>
        public RegistryKey? OpenSubKey(string name, RegistryKeyPermissionCheck permissionCheck) =>
            OpenSubKey(name, permissionCheck == RegistryKeyPermissionCheck.ReadWriteSubTree || (permissionCheck == RegistryKeyPermissionCheck.Default && _writable && !IsRoot));

        /// <summary>Retrieves a subkey with the specified name and access rights.</summary>
        public RegistryKey? OpenSubKey(string name, RegistryRights rights) =>
            OpenSubKey(name, (rights & (RegistryRights.SetValue | RegistryRights.CreateSubKey | RegistryRights.Delete)) != 0);

        /// <summary>Retrieves the specified subkey for read or read/write access, requesting the specified access rights.</summary>
        public RegistryKey? OpenSubKey(string name, RegistryKeyPermissionCheck permissionCheck, RegistryRights rights) =>
            OpenSubKey(name, permissionCheck == RegistryKeyPermissionCheck.ReadWriteSubTree || (rights & (RegistryRights.SetValue | RegistryRights.CreateSubKey | RegistryRights.Delete)) != 0);

        /// <summary>Creates a new subkey or opens an existing subkey for write access.</summary>
        public RegistryKey CreateSubKey(string subkey) => CreateSubKey(subkey, writable: true, RegistryOptions.None);

        /// <summary>Creates a new subkey or opens an existing subkey for write access, using the specified permission check option.</summary>
        public RegistryKey CreateSubKey(string subkey, RegistryKeyPermissionCheck permissionCheck) => CreateSubKey(subkey, permissionCheck != RegistryKeyPermissionCheck.ReadSubTree, RegistryOptions.None);

        /// <summary>Creates a subkey or opens a subkey for write access, using the specified permission check and registry options.</summary>
        public RegistryKey CreateSubKey(string subkey, RegistryKeyPermissionCheck permissionCheck, RegistryOptions registryOptions) => CreateSubKey(subkey, permissionCheck != RegistryKeyPermissionCheck.ReadSubTree, registryOptions);

        /// <summary>Creates a new subkey or opens an existing subkey with the specified access.</summary>
        public RegistryKey CreateSubKey(string subkey, bool writable) => CreateSubKey(subkey, writable, RegistryOptions.None);

        /// <summary>Creates a new subkey or opens an existing subkey with the specified access and options.</summary>
        public RegistryKey CreateSubKey(string subkey, bool writable, RegistryOptions options)
        {
            ArgumentNullException.ThrowIfNull(subkey);
            EnsureOpen();
            EnsureWritable();
            string path = Combine(subkey);
            lock (RegistryStore.Lock)
            {
                RegistryStore.Node node = RegistryStore.Create(path, (options & RegistryOptions.Volatile) != 0 || _volatile);
                RegistryStore.Save();
                return new RegistryKey(Display(path, node), writable, node.IsVolatile, View, isRoot: false);
            }
        }

        /// <summary>Creates a new subkey or opens an existing subkey for write access, using the specified permission check option and registry security.</summary>
        public RegistryKey CreateSubKey(string subkey, RegistryKeyPermissionCheck permissionCheck, RegistrySecurity? registrySecurity) => CreateSubKey(subkey, permissionCheck);

        /// <summary>Creates a subkey or opens a subkey for write access, using the specified permission check option, registry option, and registry security.</summary>
        public RegistryKey CreateSubKey(string subkey, RegistryKeyPermissionCheck permissionCheck, RegistryOptions registryOptions, RegistrySecurity? registrySecurity) => CreateSubKey(subkey, permissionCheck, registryOptions);

        /// <summary>Deletes the specified subkey.</summary>
        public void DeleteSubKey(string subkey) => DeleteSubKey(subkey, true);

        /// <summary>Deletes the specified subkey, and specifies whether an exception is raised if the subkey is not found.</summary>
        public void DeleteSubKey(string subkey, bool throwOnMissingSubKey)
        {
            ArgumentNullException.ThrowIfNull(subkey);
            EnsureOpen();
            EnsureWritable();
            string path = Combine(subkey);
            lock (RegistryStore.Lock)
            {
                RegistryStore.Node? node = RegistryStore.Find(path);
                if (node is null)
                {
                    if (throwOnMissingSubKey)
                    {
                        throw new ArgumentException("Cannot delete a subkey tree because the subkey does not exist.");
                    }

                    return;
                }

                if (node.Children.Count > 0)
                {
                    throw new InvalidOperationException("Registry key has subkeys and recursive removes are not supported by this method.");
                }

                Remove(path);
            }
        }

        /// <summary>Deletes a subkey and any child subkeys recursively.</summary>
        public void DeleteSubKeyTree(string subkey) => DeleteSubKeyTree(subkey, true);

        /// <summary>Deletes the specified subkey and any child subkeys recursively, and specifies whether an exception is raised if the subkey is not found.</summary>
        public void DeleteSubKeyTree(string subkey, bool throwOnMissingSubKey)
        {
            ArgumentNullException.ThrowIfNull(subkey);
            EnsureOpen();
            EnsureWritable();
            string path = Combine(subkey);
            lock (RegistryStore.Lock)
            {
                if (RegistryStore.Find(path) is null)
                {
                    if (throwOnMissingSubKey)
                    {
                        throw new ArgumentException("Cannot delete a subkey tree because the subkey does not exist.");
                    }

                    return;
                }

                Remove(path);
            }
        }

        /// <summary>Deletes the specified value from this key.</summary>
        public void DeleteValue(string name) => DeleteValue(name, true);

        /// <summary>Deletes the specified value from this key, and specifies whether an exception is raised if the value is not found.</summary>
        public void DeleteValue(string name, bool throwOnMissingValue)
        {
            EnsureOpen();
            EnsureWritable();
            lock (RegistryStore.Lock)
            {
                RegistryStore.Node? node = RegistryStore.Find(Name);
                if (node is null || !RegistryStore.DeleteValue(node, name ?? string.Empty))
                {
                    if (throwOnMissingValue)
                    {
                        throw new ArgumentException("No value exists with that name.");
                    }

                    return;
                }

                RegistryStore.Save();
            }
        }

        /// <summary>Retrieves an array of strings that contains all the subkey names.</summary>
        public string[] GetSubKeyNames()
        {
            EnsureOpen();
            lock (RegistryStore.Lock)
            {
                IEnumerable<string> stored = RegistryStore.Find(Name)?.Children.Values.Select(c => c.Name) ?? Enumerable.Empty<string>();
                return stored.Concat(RegistryDefaults.SubKeyNames(Name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
        }

        /// <summary>Retrieves an array of strings that contains all the value names associated with this key.</summary>
        public string[] GetValueNames()
        {
            EnsureOpen();
            lock (RegistryStore.Lock)
            {
                IEnumerable<string> stored = RegistryStore.Find(Name)?.ValueOrder ?? Enumerable.Empty<string>();
                return stored.Concat(RegistryDefaults.ValueNames(Name)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
        }

        /// <summary>Retrieves the value associated with the specified name, or null.</summary>
        public object? GetValue(string? name) => GetValue(name, null, RegistryValueOptions.None);

        /// <summary>Retrieves the value associated with the specified name, or <paramref name="defaultValue"/>.</summary>
        public object? GetValue(string? name, object? defaultValue) => GetValue(name, defaultValue, RegistryValueOptions.None);

        /// <summary>Retrieves the value associated with the specified name and retrieval options.</summary>
        public object? GetValue(string? name, object? defaultValue, RegistryValueOptions options)
        {
            EnsureOpen();
            if (!TryGet(name ?? string.Empty, out RegistryValueKind kind, out object? value))
            {
                return defaultValue;
            }

            return kind switch
            {
                RegistryValueKind.ExpandString when (options & RegistryValueOptions.DoNotExpandEnvironmentNames) == 0 => ExpandEnvironmentVariables((string)value!),
                RegistryValueKind.MultiString => ((string[])value!).Clone(),
                RegistryValueKind.Binary or RegistryValueKind.None or RegistryValueKind.Unknown => value is byte[] bytes ? bytes.Clone() : value,
                _ => value,
            };
        }

        /// <summary>Retrieves the registry data type of the value associated with the specified name.</summary>
        public RegistryValueKind GetValueKind(string? name)
        {
            EnsureOpen();
            return TryGet(name ?? string.Empty, out RegistryValueKind kind, out _) ? kind : throw new IOException("The specified registry key does not exist.");
        }

        /// <summary>Sets the specified name/value pair.</summary>
        public void SetValue(string? name, object value) => SetValue(name, value, RegistryValueKind.Unknown);

        /// <summary>Sets the value of a name/value pair in the registry key, using the specified registry data type.</summary>
        public void SetValue(string? name, object value, RegistryValueKind valueKind)
        {
            ArgumentNullException.ThrowIfNull(value);
            if (name is not null && name.Length > 16383)
            {
                throw new ArgumentException("Registry value names should not be greater than 16,383 characters.", nameof(name));
            }

            EnsureOpen();
            EnsureWritable();
            (RegistryValueKind kind, object data) = Convert(value, valueKind);
            lock (RegistryStore.Lock)
            {
                RegistryStore.Node node = RegistryStore.Create(Name, _volatile);
                RegistryStore.SetValue(node, name ?? string.Empty, kind, data);
                RegistryStore.Save();
            }
        }

        /// <summary>Returns the access control security for the current registry key.</summary>
        public RegistrySecurity GetAccessControl() => GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner | AccessControlSections.Group);

        /// <summary>Returns the specified sections of the access control security for the current registry key.</summary>
        public RegistrySecurity GetAccessControl(AccessControlSections includeSections)
        {
            EnsureOpen();
            return new RegistrySecurity();
        }

        /// <summary>Applies Windows access control security to an existing registry key (WPF NT: accepted, not enforced).</summary>
        public void SetAccessControl(RegistrySecurity registrySecurity)
        {
            ArgumentNullException.ThrowIfNull(registrySecurity);
            EnsureOpen();
        }

        /// <summary>Writes all the attributes of the specified open registry key into the registry.</summary>
        public void Flush()
        {
            lock (RegistryStore.Lock)
            {
                RegistryStore.Save();
            }
        }

        /// <summary>Closes the key and flushes it to disk if its contents have been modified.</summary>
        public void Close() => Dispose();

        /// <summary>Releases all resources used by the current instance of the RegistryKey class.</summary>
        public void Dispose()
        {
            // The base keys stay open (as on Windows, closing HKEY_CURRENT_USER has no effect).
            if (!IsRoot)
            {
                _closed = true;
            }
        }

        /// <summary>Retrieves a string representation of this key.</summary>
        public override string ToString()
        {
            EnsureOpen();
            return Name;
        }

        private bool TryGet(string name, out RegistryValueKind kind, out object? value)
        {
            lock (RegistryStore.Lock)
            {
                if (RegistryStore.Find(Name) is { } node && node.Values.TryGetValue(name, out var stored))
                {
                    kind = stored.Kind;
                    value = stored.Value;
                    return true;
                }
            }

            return RegistryDefaults.TryGetValue(Name, name, out kind, out value);
        }

        private static (RegistryValueKind Kind, object Data) Convert(object value, RegistryValueKind kind)
        {
            if (kind == RegistryValueKind.Unknown)
            {
                // As Windows' implementation: int is a DWORD, string[] a multi-string, byte[] binary, anything else its string.
                return value switch
                {
                    int i => (RegistryValueKind.DWord, i),
                    byte[] b => (RegistryValueKind.Binary, b.Clone()),
                    string[] s => (RegistryValueKind.MultiString, CheckStrings(s)),
                    _ => (RegistryValueKind.String, System.Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty),
                };
            }

            try
            {
                return kind switch
                {
                    RegistryValueKind.String or RegistryValueKind.ExpandString => (kind, System.Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty),
                    RegistryValueKind.MultiString => (kind, CheckStrings((string[])value)),
                    RegistryValueKind.DWord => (kind, value is uint u ? unchecked((int)u) : System.Convert.ToInt32(value, CultureInfo.InvariantCulture)),
                    RegistryValueKind.QWord => (kind, value is ulong ul ? unchecked((long)ul) : System.Convert.ToInt64(value, CultureInfo.InvariantCulture)),
                    RegistryValueKind.Binary or RegistryValueKind.None => (kind, ((byte[])value).Clone()),
                    _ => throw new ArgumentException("The specified RegistryValueKind is an invalid value.", nameof(kind)),
                };
            }
            catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException)
            {
                throw new ArgumentException($"The type of the value object did not match the specified RegistryValueKind or the object could not be properly converted.", e);
            }
        }

        private static string[] CheckStrings(string[] strings) =>
            strings.Any(s => s is null) ? throw new ArgumentException("RegistryKey.SetValue does not allow a String[] that contains a null String reference.") : (string[])strings.Clone();

        // Windows syntax (%NAME%), from the environment; unknown names stay as written.
        private static string ExpandEnvironmentVariables(string value)
        {
            System.Text.StringBuilder result = new(value.Length);
            int i = 0;
            while (i < value.Length)
            {
                int start = value.IndexOf('%', i);
                int end = start < 0 ? -1 : value.IndexOf('%', start + 1);
                if (end < 0)
                {
                    result.Append(value, i, value.Length - i);
                    break;
                }

                result.Append(value, i, start - i);
                string name = value.Substring(start + 1, end - start - 1);
                string? variable = name.Length > 0 ? Environment.GetEnvironmentVariable(name) : null;
                result.Append(variable ?? value.Substring(start, end - start + 1));
                i = end + 1;
            }

            return result.ToString();
        }

        private string Combine(string subKey)
        {
            string trimmed = subKey.Trim('\\');
            if (trimmed.Length > 255 * 2 && trimmed.Split('\\').Any(p => p.Length > 255))
            {
                throw new ArgumentException("Registry key names should not be greater than 255 characters.", nameof(subKey));
            }

            return trimmed.Length == 0 ? Name : Name + "\\" + string.Join('\\', RegistryStore.Split(trimmed));
        }

        // The key's name with the case of the stored path where it has one.
        private static string Display(string path, RegistryStore.Node? node) => path;

        private static void Remove(string path)
        {
            int slash = path.LastIndexOf('\\');
            RegistryStore.Node? parent = RegistryStore.Find(path.Substring(0, slash));
            parent?.Children.Remove(path.Substring(slash + 1));
            RegistryStore.Save();
        }

        private void EnsureOpen() => ObjectDisposedException.ThrowIf(_closed, this);

        private void EnsureWritable()
        {
            if (!_writable)
            {
                throw new UnauthorizedAccessException("Cannot write to the registry key.");
            }
        }
    }
}
