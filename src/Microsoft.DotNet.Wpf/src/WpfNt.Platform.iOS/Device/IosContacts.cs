// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Contacts;
using ContactsUI;
using Foundation;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
///  The contact picker (<c>CNContactPickerViewController</c>). It runs out of process and needs no permission: the app
///  receives only the chosen contact. The picker's contact may lack keys, so each one is checked
///  (<c>isKeyAvailable</c>) before it is read; the photo is copied to <c>Library/Caches/contacts</c>.
/// </summary>
internal sealed class IosContacts : IPlatformContacts
{
    private readonly IosDevice _device;

    internal IosContacts(IosDevice device) => _device = device;

    public Task<Contact?> PickContactAsync()
    {
        TaskCompletionSource<Contact?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CNContactPickerViewController picker = new() { Delegate = new PickerDelegate(_device, completion) };
        _device.Present(picker, () => completion.TrySetResult(null));
        return completion.Task;
    }

    private static string? Key(CNContact contact, NSString key, Func<CNContact, string?> read)
        => contact.IsKeyAvailable(key) ? read(contact) : null;

    internal static Contact Convert(CNContact source)
    {
        Contact contact = new()
        {
            Id = source.Identifier,
            NamePrefix = Key(source, CNContactKey.NamePrefix, c => c.NamePrefix),
            GivenName = Key(source, CNContactKey.GivenName, c => c.GivenName),
            MiddleName = Key(source, CNContactKey.MiddleName, c => c.MiddleName),
            FamilyName = Key(source, CNContactKey.FamilyName, c => c.FamilyName),
            NameSuffix = Key(source, CNContactKey.NameSuffix, c => c.NameSuffix),
        };

        try
        {
            string? name = CNContactFormatter.GetStringFrom(source, CNContactFormatterStyle.FullName);
            if (!string.IsNullOrWhiteSpace(name))
            {
                contact.DisplayName = name;
            }
        }
        catch (ObjCRuntime.ObjCException)
        {
            // The formatter needs name keys the picker did not fetch: the name parts make the display name.
        }

        if (source.IsKeyAvailable(CNContactKey.PhoneNumbers))
        {
            contact.Phones.AddRange(source.PhoneNumbers
                .Where(p => !string.IsNullOrEmpty(p.Value?.StringValue))
                .Select(p => new ContactPhone(p.Value.StringValue, Label(p.Label))));
        }

        if (source.IsKeyAvailable(CNContactKey.EmailAddresses))
        {
            contact.Emails.AddRange(source.EmailAddresses
                .Where(e => !string.IsNullOrEmpty(e.Value?.ToString()))
                .Select(e => new ContactEmail(e.Value.ToString(), Label(e.Label))));
        }

        contact.PhotoPath = SavePhoto(source);
        return contact;
    }

    /// <summary>The localized label of a phone number or address (<c>_$!&lt;Mobile&gt;!$_</c> → "mobile").</summary>
    private static string? Label(string? label)
        => string.IsNullOrEmpty(label) ? null : CNLabeledValue<NSString>.LocalizeLabel(new NSString(label))?.ToString();

    private static string? SavePhoto(CNContact contact)
    {
        try
        {
            NSData? data = null;
            if (contact.IsKeyAvailable(CNContactKey.ImageDataAvailable) && contact.ImageDataAvailable)
            {
                data = contact.IsKeyAvailable(CNContactKey.ImageData) ? contact.ImageData : null;
                data ??= contact.IsKeyAvailable(CNContactKey.ThumbnailImageData) ? contact.ThumbnailImageData : null;
            }

            if (data is null || data.Length == 0)
            {
                return null;
            }

            string path = IosDevice.UniquePath(IosDevice.CacheDirectory("contacts"), "contact.jpg");
            File.WriteAllBytes(path, data.ToArray());
            return path;
        }
        catch (Exception ex) when (ex is IOException or ObjCRuntime.ObjCException)
        {
            IosDevice.Log($"Device.Contacts: no photo ({ex.Message})");
            return null;
        }
    }

    private sealed class PickerDelegate : CNContactPickerDelegate
    {
        private readonly IosDevice _device;
        private readonly TaskCompletionSource<Contact?> _completion;

        internal PickerDelegate(IosDevice device, TaskCompletionSource<Contact?> completion)
        {
            _device = device;
            _completion = completion;
        }

        public override void ContactPickerDidCancel(CNContactPickerViewController picker)
        {
            _device.OnPresentedFinished();
            _completion.TrySetResult(null);
        }

        public override void DidSelectContact(CNContactPickerViewController picker, CNContact contact)
        {
            _device.OnPresentedFinished();
            try
            {
                _completion.TrySetResult(Convert(contact));
            }
            catch (Exception ex)
            {
                _completion.TrySetException(ex);
            }
        }
    }
}
