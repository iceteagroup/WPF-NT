// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using Security;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
///  Secure storage in the Keychain: generic passwords of the service <c>&lt;bundle id&gt;.wpfnt</c>, one per key,
///  readable after the first unlock of the device and never migrated to another device.
/// </summary>
internal sealed class IosSecureStorage : IPlatformSecureStorage
{
    private static string Service => (NSBundle.MainBundle.BundleIdentifier ?? "wpfnt") + ".wpfnt";

    private static SecRecord Query(string? key)
    {
        SecRecord record = new(SecKind.GenericPassword) { Service = Service };
        if (key is not null)
        {
            record.Account = key;
        }

        return record;
    }

    public string? Get(string key)
    {
        SecRecord? match = SecKeyChain.QueryAsRecord(Query(key), out SecStatusCode status);
        if (status != SecStatusCode.Success || match?.ValueData is not { } data)
        {
            if (status is not (SecStatusCode.Success or SecStatusCode.ItemNotFound))
            {
                IosDevice.Log($"Keychain: cannot read {key} ({status})");
            }

            return null;
        }

        return data.ToString(NSStringEncoding.UTF8);
    }

    public void Set(string key, string value)
    {
        SecKeyChain.Remove(Query(key));
        SecRecord record = Query(key);
        record.ValueData = NSData.FromString(value, NSStringEncoding.UTF8);
        record.Accessible = SecAccessible.AfterFirstUnlockThisDeviceOnly;
        SecStatusCode status = SecKeyChain.Add(record);
        if (status != SecStatusCode.Success)
        {
            throw new InvalidOperationException($"The Keychain refused the value of {key} ({status}).");
        }
    }

    public bool Remove(string key) => SecKeyChain.Remove(Query(key)) == SecStatusCode.Success;

    public void RemoveAll() => SecKeyChain.Remove(Query(null));
}

/// <summary>Preferences in <c>NSUserDefaults</c>: the standard defaults, or a suite per shared name.</summary>
internal sealed class IosPreferences : IPlatformPreferences
{
    private static NSUserDefaults Defaults(string? sharedName)
        => string.IsNullOrEmpty(sharedName) ? NSUserDefaults.StandardUserDefaults : new NSUserDefaults(sharedName, NSUserDefaultsType.SuiteName);

    public string? Get(string key, string? sharedName) => Defaults(sharedName).StringForKey(key);

    public void Set(string key, string? value, string? sharedName)
    {
        NSUserDefaults defaults = Defaults(sharedName);
        if (value is null)
        {
            defaults.RemoveObject(key);
        }
        else
        {
            defaults.SetString(value, key);
        }
    }

    public bool ContainsKey(string key, string? sharedName) => Defaults(sharedName).ValueForKey(new NSString(key)) is not null;

    public void Remove(string key, string? sharedName) => Defaults(sharedName).RemoveObject(key);

    public void Clear(string? sharedName)
    {
        if (string.IsNullOrEmpty(sharedName))
        {
            NSUserDefaults.StandardUserDefaults.RemovePersistentDomain(NSBundle.MainBundle.BundleIdentifier ?? string.Empty);
            return;
        }

        NSUserDefaults defaults = Defaults(sharedName);
        foreach (NSObject key in defaults.ToDictionary().Keys.ToArray())
        {
            defaults.RemoveObject(key.ToString());
        }
    }
}

/// <summary>
///  The sandbox folders: <c>Library/Application Support</c> (app data, backed up), <c>Library/Caches</c> (cache), and the
///  files of the application bundle (<c>BundleResource</c> items).
/// </summary>
internal sealed class IosFileSystem : IPlatformFileSystem
{
    private static string Library => NSSearchPath.GetDirectories(NSSearchPathDirectory.LibraryDirectory, NSSearchPathDomain.User)[0];

    internal static string Caches => NSSearchPath.GetDirectories(NSSearchPathDirectory.CachesDirectory, NSSearchPathDomain.User)[0];

    public string AppDataDirectory
    {
        get
        {
            string path = NSSearchPath.GetDirectories(NSSearchPathDirectory.ApplicationSupportDirectory, NSSearchPathDomain.User).FirstOrDefault()
                ?? Path.Combine(Library, "Application Support");
            Directory.CreateDirectory(path);
            return path;
        }
    }

    public string CacheDirectory
    {
        get
        {
            Directory.CreateDirectory(Caches);
            return Caches;
        }
    }

    private static string PackagePath(string fileName)
        => Path.Combine(NSBundle.MainBundle.BundlePath, fileName.Replace('\\', '/').TrimStart('/'));

    public Stream OpenAppPackageFile(string fileName)
        => File.Exists(PackagePath(fileName)) ? File.OpenRead(PackagePath(fileName)) : throw new FileNotFoundException($"The application bundle has no {fileName}.", fileName);

    public bool AppPackageFileExists(string fileName) => File.Exists(PackagePath(fileName));
}
