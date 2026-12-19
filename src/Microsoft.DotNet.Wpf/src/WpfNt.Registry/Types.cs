// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Microsoft.Win32
{
    /// <summary>Represents the possible values for a top-level node on a foreign machine.</summary>
    public enum RegistryHive
    {
        /// <summary>The HKEY_CLASSES_ROOT base key.</summary>
        ClassesRoot = unchecked((int)0x80000000),

        /// <summary>The HKEY_CURRENT_USER base key.</summary>
        CurrentUser = unchecked((int)0x80000001),

        /// <summary>The HKEY_LOCAL_MACHINE base key.</summary>
        LocalMachine = unchecked((int)0x80000002),

        /// <summary>The HKEY_USERS base key.</summary>
        Users = unchecked((int)0x80000003),

        /// <summary>The HKEY_PERFORMANCE_DATA base key.</summary>
        PerformanceData = unchecked((int)0x80000004),

        /// <summary>The HKEY_CURRENT_CONFIG base key.</summary>
        CurrentConfig = unchecked((int)0x80000005),
    }

    /// <summary>Specifies whether security checks are performed when opening registry keys and accessing their name/value pairs.</summary>
    public enum RegistryKeyPermissionCheck
    {
        /// <summary>The registry key inherits the mode of its parent.</summary>
        Default = 0,

        /// <summary>Security checks are not performed when accessing subkeys or values.</summary>
        ReadSubTree = 1,

        /// <summary>Security checks are not performed when accessing subkeys or values.</summary>
        ReadWriteSubTree = 2,
    }

    /// <summary>Specifies options to use when creating a registry key.</summary>
    [Flags]
    public enum RegistryOptions
    {
        /// <summary>A non-volatile key.</summary>
        None = 0,

        /// <summary>A volatile key: the information is stored in memory and is not preserved.</summary>
        Volatile = 1,
    }

    /// <summary>Specifies the data types to use when storing values in the registry, or identifies the data type of a value in the registry.</summary>
    public enum RegistryValueKind
    {
        /// <summary>No data type.</summary>
        None = -1,

        /// <summary>An unsupported registry data type.</summary>
        Unknown = 0,

        /// <summary>A null-terminated string.</summary>
        String = 1,

        /// <summary>A string with unexpanded references to environment variables.</summary>
        ExpandString = 2,

        /// <summary>Binary data in any form.</summary>
        Binary = 3,

        /// <summary>A 32-bit binary number.</summary>
        DWord = 4,

        /// <summary>An array of null-terminated strings.</summary>
        MultiString = 7,

        /// <summary>A 64-bit binary number.</summary>
        QWord = 11,
    }

    /// <summary>Specifies optional behavior when retrieving name/value pairs from a registry key.</summary>
    [Flags]
    public enum RegistryValueOptions
    {
        /// <summary>No optional behavior is specified.</summary>
        None = 0,

        /// <summary>A value of type ExpandString is retrieved without expanding its embedded environment variables.</summary>
        DoNotExpandEnvironmentNames = 1,
    }

    /// <summary>Specifies which registry view to target on a 64-bit operating system.</summary>
    public enum RegistryView
    {
        /// <summary>The default view.</summary>
        Default = 0,

        /// <summary>The 64-bit view.</summary>
        Registry64 = 0x100,

        /// <summary>The 32-bit view.</summary>
        Registry32 = 0x200,
    }
}

namespace Microsoft.Win32.SafeHandles
{
    /// <summary>Represents a safe handle to the Windows registry (WPF NT: a key of its emulated registry, not an operating system handle).</summary>
    public sealed class SafeRegistryHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        /// <summary>Initializes a new instance of the class.</summary>
        public SafeRegistryHandle()
            : base(true)
        {
        }

        /// <summary>Initializes a new instance of the class.</summary>
        public SafeRegistryHandle(IntPtr preexistingHandle, bool ownsHandle)
            : base(ownsHandle)
        {
            SetHandle(preexistingHandle);
        }

        /// <inheritdoc/>
        protected override bool ReleaseHandle() => true;
    }
}

namespace System.Security.AccessControl
{
    /// <summary>Specifies the access control rights that can be applied to registry objects.</summary>
    [Flags]
    public enum RegistryRights
    {
        /// <summary>The right to query the name/value pairs in a registry key.</summary>
        QueryValues = 1,

        /// <summary>The right to create, delete, or set name/value pairs in a registry key.</summary>
        SetValue = 2,

        /// <summary>The right to create subkeys of a registry key.</summary>
        CreateSubKey = 4,

        /// <summary>The right to list the subkeys of a registry key.</summary>
        EnumerateSubKeys = 8,

        /// <summary>The right to request notification of changes on a registry key.</summary>
        Notify = 16,

        /// <summary>Reserved for system use.</summary>
        CreateLink = 32,

        /// <summary>The right to delete a registry key.</summary>
        Delete = 0x10000,

        /// <summary>The right to open and copy the access rules and audit rules for a registry key.</summary>
        ReadPermissions = 0x20000,

        /// <summary>The right to create, delete, and set the name/value pairs in a registry key, ...</summary>
        WriteKey = 0x20006,

        /// <summary>Same as ReadKey.</summary>
        ExecuteKey = 0x20019,

        /// <summary>The right to query the name/value pairs in a registry key, to request notification of changes, to enumerate its subkeys, and to read its access rules and audit rules.</summary>
        ReadKey = 0x20019,

        /// <summary>The right to change the access rules and audit rules associated with a registry key.</summary>
        ChangePermissions = 0x40000,

        /// <summary>The right to change the owner of a registry key.</summary>
        TakeOwnership = 0x80000,

        /// <summary>The right to exert full control over a registry key.</summary>
        FullControl = 0xF003F,
    }

    /// <summary>Represents a set of access rights allowed or denied for a user or group.</summary>
    public sealed class RegistryAccessRule : AccessRule
    {
        /// <summary>Initializes a new instance of the class.</summary>
        public RegistryAccessRule(IdentityReference identity, RegistryRights registryRights, AccessControlType type)
            : this(identity, (int)registryRights, false, InheritanceFlags.None, PropagationFlags.None, type)
        {
        }

        /// <summary>Initializes a new instance of the class.</summary>
        public RegistryAccessRule(string identity, RegistryRights registryRights, AccessControlType type)
            : this(new NTAccount(identity), (int)registryRights, false, InheritanceFlags.None, PropagationFlags.None, type)
        {
        }

        /// <summary>Initializes a new instance of the class.</summary>
        public RegistryAccessRule(IdentityReference identity, RegistryRights registryRights, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AccessControlType type)
            : this(identity, (int)registryRights, false, inheritanceFlags, propagationFlags, type)
        {
        }

        /// <summary>Initializes a new instance of the class.</summary>
        public RegistryAccessRule(string identity, RegistryRights registryRights, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AccessControlType type)
            : this(new NTAccount(identity), (int)registryRights, false, inheritanceFlags, propagationFlags, type)
        {
        }

        internal RegistryAccessRule(IdentityReference identity, int accessMask, bool isInherited, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AccessControlType type)
            : base(identity, accessMask, isInherited, inheritanceFlags, propagationFlags, type)
        {
        }

        /// <summary>Gets the rights allowed or denied by the access rule.</summary>
        public RegistryRights RegistryRights => (RegistryRights)AccessMask;
    }

    /// <summary>Represents a set of access rights to be audited for a user or group.</summary>
    public sealed class RegistryAuditRule : AuditRule
    {
        /// <summary>Initializes a new instance of the class.</summary>
        public RegistryAuditRule(IdentityReference identity, RegistryRights registryRights, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AuditFlags flags)
            : this(identity, (int)registryRights, false, inheritanceFlags, propagationFlags, flags)
        {
        }

        /// <summary>Initializes a new instance of the class.</summary>
        public RegistryAuditRule(string identity, RegistryRights registryRights, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AuditFlags flags)
            : this(new NTAccount(identity), (int)registryRights, false, inheritanceFlags, propagationFlags, flags)
        {
        }

        internal RegistryAuditRule(IdentityReference identity, int accessMask, bool isInherited, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AuditFlags flags)
            : base(identity, accessMask, isInherited, inheritanceFlags, propagationFlags, flags)
        {
        }

        /// <summary>Gets the access rights affected by the audit rule.</summary>
        public RegistryRights RegistryRights => (RegistryRights)AccessMask;
    }

    /// <summary>Represents the Windows access control security for a registry key (WPF NT: kept, not enforced).</summary>
    public sealed class RegistrySecurity : NativeObjectSecurity
    {
        /// <summary>Initializes a new instance of the class with default values.</summary>
        public RegistrySecurity()
            : base(true, ResourceType.RegistryKey)
        {
        }

        /// <inheritdoc/>
        public override Type AccessRightType => typeof(RegistryRights);

        /// <inheritdoc/>
        public override Type AccessRuleType => typeof(RegistryAccessRule);

        /// <inheritdoc/>
        public override Type AuditRuleType => typeof(RegistryAuditRule);

        /// <inheritdoc/>
        public override AccessRule AccessRuleFactory(IdentityReference identityReference, int accessMask, bool isInherited, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AccessControlType type)
            => new RegistryAccessRule(identityReference, accessMask, isInherited, inheritanceFlags, propagationFlags, type);

        /// <inheritdoc/>
        public override AuditRule AuditRuleFactory(IdentityReference identityReference, int accessMask, bool isInherited, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AuditFlags flags)
            => new RegistryAuditRule(identityReference, accessMask, isInherited, inheritanceFlags, propagationFlags, flags);

        /// <summary>Searches for a matching access control with which the new rule can be merged; adds the rule if none is found.</summary>
        public void AddAccessRule(RegistryAccessRule rule) => base.AddAccessRule(rule);

        /// <summary>Removes all access control rules with the same user and AccessControlType, then adds the rule.</summary>
        public void SetAccessRule(RegistryAccessRule rule) => base.SetAccessRule(rule);

        /// <summary>Removes all access control rules with the same user, then adds the rule.</summary>
        public void ResetAccessRule(RegistryAccessRule rule) => base.ResetAccessRule(rule);

        /// <summary>Removes access control rules with the same user and AccessControlType and compatible flags.</summary>
        public bool RemoveAccessRule(RegistryAccessRule rule) => base.RemoveAccessRule(rule);

        /// <summary>Removes all access control rules with the same user and AccessControlType.</summary>
        public void RemoveAccessRuleAll(RegistryAccessRule rule) => base.RemoveAccessRuleAll(rule);

        /// <summary>Removes the access control rule that exactly matches the rule.</summary>
        public void RemoveAccessRuleSpecific(RegistryAccessRule rule) => base.RemoveAccessRuleSpecific(rule);

        /// <summary>Searches for an audit rule with which the new rule can be merged; adds the rule if none is found.</summary>
        public void AddAuditRule(RegistryAuditRule rule) => base.AddAuditRule(rule);

        /// <summary>Removes all audit rules with the same user, then adds the rule.</summary>
        public void SetAuditRule(RegistryAuditRule rule) => base.SetAuditRule(rule);

        /// <summary>Removes audit rules with the same user and compatible flags.</summary>
        public bool RemoveAuditRule(RegistryAuditRule rule) => base.RemoveAuditRule(rule);

        /// <summary>Removes all audit rules with the same user.</summary>
        public void RemoveAuditRuleAll(RegistryAuditRule rule) => base.RemoveAuditRuleAll(rule);

        /// <summary>Removes the audit rule that exactly matches the rule.</summary>
        public void RemoveAuditRuleSpecific(RegistryAuditRule rule) => base.RemoveAuditRuleSpecific(rule);
    }
}
