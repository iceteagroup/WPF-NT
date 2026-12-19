// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;

namespace MS.Internal.Automation
{
    /// <summary>
    /// UI Automation identifiers outside Win32 (what <c>UiaLookupId</c> and the reserved values of UIAutomationCore are
    /// on Windows). Ids are stable within a process; the accessibility bridges map them to their platform's APIs.
    /// </summary>
    internal static class ManagedUiaIds
    {
        private static readonly Dictionary<(UiaCoreTypesApi.AutomationIdType, Guid), int> s_ids = new();
        private static readonly Dictionary<UiaCoreTypesApi.AutomationIdType, int> s_next = new();

        /// <summary>Gets the sentinel for "not supported" property values.</summary>
        internal static object NotSupported { get; } = new Sentinel("NotSupported");

        /// <summary>Gets the sentinel for mixed text attribute values.</summary>
        internal static object MixedAttribute { get; } = new Sentinel("MixedAttribute");

        internal static int Lookup(UiaCoreTypesApi.AutomationIdType type, Guid guid)
        {
            lock (s_ids)
            {
                if (!s_ids.TryGetValue((type, guid), out int id))
                {
                    if (!s_next.TryGetValue(type, out id))
                    {
                        // The bases of UIAutomationCore's id ranges.
                        id = type switch
                        {
                            UiaCoreTypesApi.AutomationIdType.Pattern => 10000,
                            UiaCoreTypesApi.AutomationIdType.Event => 20000,
                            UiaCoreTypesApi.AutomationIdType.Property => 30000,
                            UiaCoreTypesApi.AutomationIdType.TextAttribute => 40000,
                            UiaCoreTypesApi.AutomationIdType.ControlType => 50000,
                            _ => 60000,
                        };
                    }

                    s_next[type] = id + 1;
                    s_ids[(type, guid)] = id;
                }

                return id;
            }
        }

        private sealed class Sentinel(string name)
        {
            public override string ToString() => name;
        }
    }
}
