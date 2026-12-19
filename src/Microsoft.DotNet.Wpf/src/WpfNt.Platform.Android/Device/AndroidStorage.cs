// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using AContext = Android.Content.Context;
using AFileCreationMode = Android.Content.FileCreationMode;
using ISharedPreferences = Android.Content.ISharedPreferences;

namespace WpfNt.Platform.Android;

/// <summary>
///  Secure storage: values encrypted with AES-256-GCM under a key of the Android Keystore (never leaves the secure
///  hardware when there is one), stored in base64 (IV + ciphertext) in a private SharedPreferences file. A value that
///  cannot be decrypted (the key was lost: app data restored on another device) reads as <see langword="null"/>.
/// </summary>
internal sealed class AndroidSecureStorage : IPlatformSecureStorage
{
    private const string KeyStoreName = "AndroidKeyStore";
    private const string KeyAlias = "wpfnt.securestorage";
    private const string Transformation = "AES/GCM/NoPadding";
    private const int IvLength = 12;
    private readonly AndroidDevice _device;
    private readonly object _lock = new();

    internal AndroidSecureStorage(AndroidDevice device) => _device = device;

    private ISharedPreferences Store => _device.Context.GetSharedPreferences(KeyAlias, AFileCreationMode.Private)!;

    private static Java.Security.IKey Key()
    {
        Java.Security.KeyStore store = Java.Security.KeyStore.GetInstance(KeyStoreName)!;
        store.Load(null);

        // The binding returns an IKey wrapper (not ISecretKey): test for IKey, or a new key would be made each time.
        if (store.GetKey(KeyAlias, null) is Java.Security.IKey existing)
        {
            return existing;
        }

        Javax.Crypto.KeyGenerator generator = Javax.Crypto.KeyGenerator.GetInstance(global::Android.Security.Keystore.KeyProperties.KeyAlgorithmAes, KeyStoreName)!;
        generator.Init(new global::Android.Security.Keystore.KeyGenParameterSpec.Builder(KeyAlias, global::Android.Security.Keystore.KeyStorePurpose.Encrypt | global::Android.Security.Keystore.KeyStorePurpose.Decrypt)
            .SetBlockModes(global::Android.Security.Keystore.KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(global::Android.Security.Keystore.KeyProperties.EncryptionPaddingNone)!
            .SetKeySize(256)!
            .Build());
        return generator.GenerateKey()!;
    }

    public string? Get(string key)
    {
        lock (_lock)
        {
            string? stored = Store.GetString(key, null);
            if (stored is null)
            {
                return null;
            }

            try
            {
                byte[] data = Convert.FromBase64String(stored);
                Javax.Crypto.Cipher cipher = Javax.Crypto.Cipher.GetInstance(Transformation)!;
                cipher.Init(Javax.Crypto.CipherMode.DecryptMode, Key(), new Javax.Crypto.Spec.GCMParameterSpec(128, data[..IvLength]));
                byte[] plain = cipher.DoFinal(data[IvLength..])!;
                return Encoding.UTF8.GetString(plain);
            }
            catch (Exception ex) when (ex is FormatException or Java.Lang.Exception)
            {
                AndroidDevice.Log($"SecureStorage: cannot decrypt {key} ({ex.Message}); removed");
                Store.Edit()!.Remove(key)!.Apply();
                return null;
            }
        }
    }

    public void Set(string key, string value)
    {
        lock (_lock)
        {
            Javax.Crypto.Cipher cipher = Javax.Crypto.Cipher.GetInstance(Transformation)!;
            cipher.Init(Javax.Crypto.CipherMode.EncryptMode, Key());
            byte[] iv = cipher.GetIV()!;
            byte[] encrypted = cipher.DoFinal(Encoding.UTF8.GetBytes(value))!;
            byte[] data = new byte[iv.Length + encrypted.Length];
            iv.CopyTo(data, 0);
            encrypted.CopyTo(data, iv.Length);
            Store.Edit()!.PutString(key, Convert.ToBase64String(data))!.Commit();
        }
    }

    public bool Remove(string key)
    {
        lock (_lock)
        {
            bool had = Store.Contains(key);
            Store.Edit()!.Remove(key)!.Commit();
            return had;
        }
    }

    public void RemoveAll()
    {
        lock (_lock)
        {
            Store.Edit()!.Clear()!.Commit();
        }
    }
}

/// <summary>Preferences in SharedPreferences: <c>wpfnt.preferences</c>, or the shared name.</summary>
internal sealed class AndroidPreferences : IPlatformPreferences
{
    private readonly AndroidDevice _device;

    internal AndroidPreferences(AndroidDevice device) => _device = device;

    private ISharedPreferences Store(string? sharedName)
        => _device.Context.GetSharedPreferences(string.IsNullOrEmpty(sharedName) ? "wpfnt.preferences" : sharedName, AFileCreationMode.Private)!;

    public string? Get(string key, string? sharedName)
    {
        try
        {
            return Store(sharedName).GetString(key, null);
        }
        catch (Java.Lang.ClassCastException)
        {
            // A value written natively with another type.
            return Store(sharedName).All?[key]?.ToString();
        }
    }

    public void Set(string key, string? value, string? sharedName)
    {
        global::Android.Content.ISharedPreferencesEditor editor = Store(sharedName).Edit()!;
        if (value is null)
        {
            editor.Remove(key);
        }
        else
        {
            editor.PutString(key, value);
        }

        editor.Apply();
    }

    public bool ContainsKey(string key, string? sharedName) => Store(sharedName).Contains(key);

    public void Remove(string key, string? sharedName) => Store(sharedName).Edit()!.Remove(key)!.Apply();

    public void Clear(string? sharedName) => Store(sharedName).Edit()!.Clear()!.Apply();
}

/// <summary>The private folders of the app (<c>getFilesDir</c>, <c>getCacheDir</c>) and its assets.</summary>
internal sealed class AndroidFileSystem : IPlatformFileSystem
{
    private readonly AndroidDevice _device;

    internal AndroidFileSystem(AndroidDevice device) => _device = device;

    private AContext Context => _device.Context;

    public string AppDataDirectory => Context.FilesDir!.AbsolutePath;

    public string CacheDirectory => Context.CacheDir!.AbsolutePath;

    public Stream OpenAppPackageFile(string fileName)
    {
        try
        {
            return Context.Assets!.Open(fileName.Replace('\\', '/').TrimStart('/'));
        }
        catch (Java.IO.IOException ex)
        {
            throw new FileNotFoundException($"The asset {fileName} does not exist.", fileName, ex);
        }
    }

    public bool AppPackageFileExists(string fileName)
    {
        try
        {
            using Stream stream = OpenAppPackageFile(fileName);
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }
}
