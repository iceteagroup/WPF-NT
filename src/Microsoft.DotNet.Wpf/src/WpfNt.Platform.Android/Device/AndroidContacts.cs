// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using AContactsContract = Android.Provider.ContactsContract;
using AContentResolver = Android.Content.ContentResolver;
using AIntent = Android.Content.Intent;
using AResult = Android.App.Result;
using AUri = Android.Net.Uri;

namespace WpfNt.Platform.Android;

/// <summary>
///  The contact picker of the Contacts app (<c>ACTION_PICK</c> on <c>ContactsContract.Contacts</c>). The picked
///  contact comes with a temporary read grant for its own row: the display name and photo. Its phone numbers, e-mail
///  addresses and name parts are in the data table, which needs <c>READ_CONTACTS</c>: when the app manifest declares
///  it, the permission is requested before the picker opens; without it the contact has its name and photo only.
/// </summary>
internal sealed class AndroidContacts : IPlatformContacts
{
    private const string ReadContacts = "android.permission.READ_CONTACTS";

    // ContactsContract.CommonDataKinds MIME types and columns.
    private const string NameType = "vnd.android.cursor.item/name";
    private const string PhoneType = "vnd.android.cursor.item/phone_v2";
    private const string EmailType = "vnd.android.cursor.item/email_v2";

    private readonly AndroidDevice _device;

    internal AndroidContacts(AndroidDevice device) => _device = device;

    public async Task<Contact?> PickContactAsync()
    {
        bool canReadData = false;
        if (_device.IsDeclared(ReadContacts))
        {
            canReadData = await _device.Permissions.RequestAsync(PermissionType.ContactsRead).ConfigureAwait(false) == PermissionStatus.Granted;
        }
        else
        {
            AndroidDevice.Log("Device.Contacts: READ_CONTACTS is not declared, the contact has its name and photo only");
        }

        AIntent intent = new(AIntent.ActionPick, AContactsContract.Contacts.ContentUri);
        (AResult result, AIntent? data) = await _device.StartForResultAsync(intent).ConfigureAwait(false);
        if (result != AResult.Ok || data?.Data is not { } uri)
        {
            return null;
        }

        global::Android.Content.Context context = _device.Context;
        return await Task.Run(() => Read(context, uri, canReadData)).ConfigureAwait(false);
    }

    private static Contact? Read(global::Android.Content.Context context, AUri uri, bool canReadData)
    {
        AContentResolver resolver = context.ContentResolver!;
        Contact contact = new() { Id = uri.ToString() };
        string? contactId = null;
        using (global::Android.Database.ICursor? cursor = resolver.Query(uri, ["_id", "display_name", "lookup"], null, null, null))
        {
            if (cursor is null || !cursor.MoveToFirst())
            {
                return null;
            }

            contactId = cursor.GetString(0);
            contact.DisplayName = cursor.GetString(1) ?? string.Empty;
        }

        contact.PhotoPath = SavePhoto(context, resolver, uri, contactId);
        if (canReadData && contactId is not null)
        {
            try
            {
                ReadData(resolver, contactId, contact);
            }
            catch (Java.Lang.SecurityException ex)
            {
                AndroidDevice.Log($"Device.Contacts: cannot read the contact data: {ex.Message}");
            }
        }

        return contact;
    }

    private static void ReadData(AContentResolver resolver, string contactId, Contact contact)
    {
        using global::Android.Database.ICursor? cursor = resolver.Query(
            AContactsContract.Data.ContentUri!,
            ["mimetype", "data1", "data2", "data3", "data4", "data5", "data6"],
            "contact_id = ?",
            [contactId],
            null);
        if (cursor is null)
        {
            return;
        }

        while (cursor.MoveToNext())
        {
            string? mime = cursor.GetString(0);
            string? data1 = cursor.GetString(1);
            switch (mime)
            {
                case NameType:
                    contact.GivenName = cursor.GetString(2);
                    contact.FamilyName = cursor.GetString(3);
                    contact.NamePrefix = cursor.GetString(4);
                    contact.MiddleName = cursor.GetString(5);
                    contact.NameSuffix = cursor.GetString(6);
                    break;
                case PhoneType when !string.IsNullOrEmpty(data1):
                    contact.Phones.Add(new ContactPhone(data1, PhoneLabel(cursor.IsNull(2) ? 0 : cursor.GetInt(2), cursor.GetString(3))));
                    break;
                case EmailType when !string.IsNullOrEmpty(data1):
                    contact.Emails.Add(new ContactEmail(data1, EmailLabel(cursor.IsNull(2) ? 0 : cursor.GetInt(2), cursor.GetString(3))));
                    break;
            }
        }
    }

    private static string? PhoneLabel(int type, string? custom) => type switch
    {
        0 => custom,
        1 => "home",
        2 => "mobile",
        3 => "work",
        4 => "work fax",
        5 => "home fax",
        6 => "pager",
        7 => "other",
        12 => "main",
        _ => custom,
    };

    private static string? EmailLabel(int type, string? custom) => type switch
    {
        0 => custom,
        1 => "home",
        2 => "work",
        3 => "other",
        4 => "mobile",
        _ => custom,
    };

    /// <summary>Copies the contact's photo (the high resolution one when there is one) to the cache.</summary>
    private static string? SavePhoto(global::Android.Content.Context context, AContentResolver resolver, AUri uri, string? contactId)
    {
        try
        {
            using Stream? photo = AContactsContract.Contacts.OpenContactPhotoInputStream(resolver, uri, true);
            if (photo is null)
            {
                return null;
            }

            string directory = Path.Combine(context.CacheDir!.AbsolutePath, "contacts");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, $"contact-{contactId ?? Guid.NewGuid().ToString("N")}.jpg");
            using (FileStream output = File.Create(path))
            {
                photo.CopyTo(output);
            }

            return path;
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or IOException)
        {
            AndroidDevice.Log($"Device.Contacts: no photo ({ex.Message})");
            return null;
        }
    }
}
