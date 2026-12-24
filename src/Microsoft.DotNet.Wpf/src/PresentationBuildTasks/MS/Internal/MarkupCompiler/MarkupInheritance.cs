// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Markup;
using System.Xml;
using MS.Internal.Tasks;
using MS.Internal.Markup;

namespace MS.Internal
{
    /// <summary>
    /// Visual inheritance: what a XAML class inherits from a base class that was itself defined in XAML. An element
    /// with the name of an inherited element changes that element instead of creating a new one, so the compiler
    /// needs the names of the base class, and they get no second field.
    /// </summary>
    internal sealed class MarkupInheritance
    {
        internal sealed class Member
        {
            internal Member(string declaringClass, Type type, bool isAccessible)
            {
                DeclaringClass = declaringClass;
                Type = type;
                IsAccessible = isAccessible;
            }

            internal string DeclaringClass { get; }

            /// <summary>Null while the base class is known only from its XAML (pass 1).</summary>
            internal Type Type { get; }

            internal bool IsAccessible { get; }
        }

        /// <summary>A XAML file of the project, as far as a derived class needs it.</summary>
        internal sealed class Page
        {
            internal string BaseNamespace;
            internal string BaseName;
            internal readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        private readonly Dictionary<string, Member> _members = new Dictionary<string, Member>(StringComparer.Ordinal);

        /// <summary>True when a base class was defined in XAML.</summary>
        internal bool IsDerivedFromXaml { get; private set; }

        /// <summary>
        /// True in pass 1 when the base class is written in code in this project: whether it derives from a XAML class
        /// is known in pass 2, when the project's own types can be read.
        /// </summary>
        internal bool IsUnknown { get; private set; }

        internal Member Find(string name)
        {
            return name != null && _members.TryGetValue(name, out Member member) ? member : null;
        }

        /// <summary>Reads what is inherited from a compiled base class.</summary>
        internal static MarkupInheritance FromType(Type baseType)
        {
            var result = new MarkupInheritance();
            result.AddType(baseType);
            return result;
        }

        /// <summary>Reads what is inherited from a base class of this project (pass 1).</summary>
        internal static MarkupInheritance FromProject(string baseClass, IReadOnlyDictionary<string, Page> pages, Func<string, string, Type> resolveType)
        {
            var result = new MarkupInheritance();
            var visited = new HashSet<string>(StringComparer.Ordinal);

            while (baseClass != null && visited.Add(baseClass))
            {
                if (!pages.TryGetValue(baseClass, out Page page))
                {
                    result.IsUnknown = true;
                    break;
                }

                result.IsDerivedFromXaml = true;
                foreach (KeyValuePair<string, string> name in page.Names)
                {
                    result.Add(name.Key, new Member(baseClass, null, !IsPrivate(name.Value)));
                }

                if (TryGetLocalNamespace(page.BaseNamespace, out string clrNamespace))
                {
                    baseClass = clrNamespace.Length == 0 ? page.BaseName : clrNamespace + "." + page.BaseName;
                }
                else
                {
                    Type type = resolveType(page.BaseNamespace, page.BaseName);
                    if (type != null)
                    {
                        result.AddType(type);
                    }

                    baseClass = null;
                }
            }

            return result;
        }

        /// <summary>Reads the class, the base class and the names of a XAML file. Null when it has no x:Class.</summary>
        internal static Page ReadPage(Stream stream, string assemblyName, out string className)
        {
            className = null;
            var page = new Page();
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true, IgnoreWhitespace = true };

            using (XmlReader reader = XmlReader.Create(stream, settings))
            {
                // names below these elements belong to a scope of their own and have no field.
                int nestedScope = int.MaxValue;

                while (reader.Read())
                {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth <= nestedScope)
                    {
                        nestedScope = int.MaxValue;
                    }

                    if (reader.NodeType != XmlNodeType.Element)
                    {
                        continue;
                    }

                    if (className == null)
                    {
                        className = reader.GetAttribute("Class", XamlReaderHelper.DefinitionNamespaceURI)?.Trim();
                        if (string.IsNullOrEmpty(className))
                        {
                            className = null;
                            return null;
                        }

                        page.BaseName = reader.LocalName;
                        page.BaseNamespace = RemoveLocalAssembly(reader.NamespaceURI, assemblyName);
                    }

                    if (nestedScope != int.MaxValue)
                    {
                        continue;
                    }

                    if (!reader.IsEmptyElement && IsNameScope(reader.LocalName))
                    {
                        nestedScope = reader.Depth;
                    }

                    string name = reader.GetAttribute("Name", XamlReaderHelper.DefinitionNamespaceURI) ?? reader.GetAttribute("Name");
                    if (!string.IsNullOrEmpty(name))
                    {
                        page.Names[name] = reader.GetAttribute("FieldModifier", XamlReaderHelper.DefinitionNamespaceURI);
                    }
                }
            }

            return page;
        }

        // A property element with a template (Button.Template) holds the template element, which is found by itself.
        private static bool IsNameScope(string element)
        {
            return element == "Style" || element == "ResourceDictionary" || element.EndsWith(".Resources", StringComparison.Ordinal)
                || (element.EndsWith("Template", StringComparison.Ordinal) && element.IndexOf('.') < 0);
        }

        private void AddType(Type type)
        {
            // The interface is implemented by the classes generated from XAML, and by the classes derived from them.
            Type connector = KnownTypes.Types[(int)KnownElements.IComponentConnector];
            for (; type != null && connector.IsAssignableFrom(type); type = type.BaseType)
            {
                const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                if (type.GetMethod(MarkupCompiler.INITIALIZE_COMPONENT, Declared, null, Type.EmptyTypes, null) == null)
                {
                    continue; // written in code, between two XAML classes.
                }

                IsDerivedFromXaml = true;
                foreach (FieldInfo field in type.GetFields(Declared))
                {
                    if (field.Name == MarkupCompiler.CONTENT_LOADED)
                    {
                        continue;
                    }

                    // Visual Basic: the field of a WithEvents property, which has the name and the modifier.
                    if (field.Name.StartsWith("_", StringComparison.Ordinal))
                    {
                        string propertyName = field.Name.Substring(1);
                        MethodInfo getter = IsWithEventsField(field)
                            ? type.GetProperty(propertyName, Declared)?.GetGetMethod(nonPublic: true)
                            : null;
                        if (getter != null)
                        {
                            Add(propertyName, new Member(type.FullName, field.FieldType, IsAccessible(getter, type)));
                            continue;
                        }
                    }

                    bool isAccessible = field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly
                        || ((field.IsAssembly || field.IsFamilyAndAssembly) && ReflectionHelper.IsInternalAllowedOnType(type));

                    Add(field.Name, new Member(type.FullName, field.FieldType, isAccessible));
                }
            }
        }

        private static bool IsWithEventsField(FieldInfo field)
        {
            foreach (CustomAttributeData attribute in field.GetCustomAttributesData())
            {
                if (attribute.Constructor.DeclaringType.FullName == "System.Runtime.CompilerServices.AccessedThroughPropertyAttribute")
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsAccessible(MethodInfo method, Type type)
        {
            return method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly
                || ((method.IsAssembly || method.IsFamilyAndAssembly) && ReflectionHelper.IsInternalAllowedOnType(type));
        }

        // The class nearest to the derived one wins, as it does in the language.
        private void Add(string name, Member member)
        {
            if (!_members.ContainsKey(name))
            {
                _members.Add(name, member);
            }
        }

        private static bool IsPrivate(string fieldModifier)
        {
            return fieldModifier != null && string.Equals(fieldModifier.Trim(), "private", StringComparison.OrdinalIgnoreCase);
        }

        private const string ClrNamespacePrefix = "clr-namespace:";
        private const string AssemblyPart = ";assembly=";

        private static string RemoveLocalAssembly(string xmlNamespace, string assemblyName)
        {
            int index = xmlNamespace.IndexOf(AssemblyPart, StringComparison.Ordinal);
            return xmlNamespace.StartsWith(ClrNamespacePrefix, StringComparison.Ordinal) && index > 0
                && string.Equals(xmlNamespace.Substring(index + AssemblyPart.Length).Trim(), assemblyName, StringComparison.OrdinalIgnoreCase)
                    ? xmlNamespace.Substring(0, index)
                    : xmlNamespace;
        }

        private static bool TryGetLocalNamespace(string xmlNamespace, out string clrNamespace)
        {
            clrNamespace = null;
            if (!xmlNamespace.StartsWith(ClrNamespacePrefix, StringComparison.Ordinal))
            {
                return false;
            }

            clrNamespace = xmlNamespace.Substring(ClrNamespacePrefix.Length).TrimEnd(';').Trim();
            return clrNamespace.IndexOf(';') < 0;
        }
    }
}
