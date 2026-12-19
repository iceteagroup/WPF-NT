// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;

/// <summary>
/// <c>--audit &lt;app.dll&gt;...</c>: lists the Windows Forms and System.Drawing types and members that applications
/// reference (their TypeRef and MemberRef rows, metadata only) and that the targets (winforms-nt, SDM) do not have, by
/// name and signature. A reference the targets lack fails at run time (TypeLoadException, MissingMethodException,
/// MissingFieldException) when the code that uses it is compiled.
/// </summary>
internal static class Audit
{
    // The assemblies whose references are checked: Microsoft's Windows Forms and System.Drawing assemblies (the facade
    // set), and winforms-nt's own names.
    private static readonly HashSet<string> s_checked = new(StringComparer.Ordinal)
    {
        "System.Windows.Forms", "System.Windows.Forms.Primitives", "System.Windows.Forms.Design", "System.Windows.Forms.Design.Editors",
        "System.Design", "System.Drawing.Design", "System.Drawing", "System.Drawing.Common", "System.Windows.Forms.NT", "System.Drawing.Managed",
    };

    public static string Run(IReadOnlyList<string> apps, IReadOnlyList<string> targets, IReadOnlyDictionary<string, ReferenceAssembly> references)
    {
        var index = new TargetIndex(targets);
        var report = new StringBuilder();
        foreach (string app in apps)
        {
            using var pe = new PEReader(File.OpenRead(app));
            MetadataReader reader = pe.GetMetadataReader();
            var provider = new NameProvider();
            var missingTypes = new SortedSet<string>(StringComparer.Ordinal);
            var missingMembers = new SortedSet<string>(StringComparer.Ordinal);
            int types = 0, members = 0;

            foreach (TypeReferenceHandle handle in reader.TypeReferences)
            {
                if (Scope(reader, handle) is not { } scope || !s_checked.Contains(scope) || ForwardedOutside(references, scope, NameProvider.TopLevelName(reader, handle)))
                {
                    continue;
                }

                types++;
                string name = NameProvider.FullName(reader, handle);
                if (!index.Types.ContainsKey(name))
                {
                    missingTypes.Add($"`{name}` ({scope})");
                }
            }

            foreach (MemberReferenceHandle handle in reader.MemberReferences)
            {
                MemberReference member = reader.GetMemberReference(handle);
                if (ParentType(reader, member.Parent) is not { } parent || Scope(reader, parent) is not { } scope || !s_checked.Contains(scope)
                    || ForwardedOutside(references, scope, NameProvider.TopLevelName(reader, parent)))
                {
                    continue;
                }

                members++;
                string typeName = NameProvider.FullName(reader, parent);
                string memberName = reader.GetString(member.Name);
                string signature = member.GetKind() == MemberReferenceKind.Method
                    ? NameProvider.Method(member.DecodeMethodSignature(provider, null))
                    : member.DecodeFieldSignature(provider, null);
                if (!index.Types.ContainsKey(typeName))
                {
                    continue; // already listed as a missing type
                }

                if (!index.HasMember(typeName, memberName, signature))
                {
                    missingMembers.Add($"`{typeName}::{memberName}{(member.GetKind() == MemberReferenceKind.Method ? signature : " : " + signature)}`");
                }
            }

            report.AppendLine($"## {Path.GetFileName(app)}");
            report.AppendLine();
            report.AppendLine($"{types} Windows Forms/System.Drawing types and {members} members referenced; {missingTypes.Count} types and {missingMembers.Count} members missing in {string.Join(", ", targets.Select(Path.GetFileNameWithoutExtension))}.");
            report.AppendLine();
            foreach (string type in missingTypes)
            {
                report.AppendLine($"- type {type}");
            }

            foreach (string member in missingMembers)
            {
                report.AppendLine($"- member {member}");
            }

            report.AppendLine();
        }

        return report.ToString();
    }

    // A type Microsoft's facade forwards outside the Windows Forms set (System.Drawing.Color -> System.Drawing.Primitives).
    private static bool ForwardedOutside(IReadOnlyDictionary<string, ReferenceAssembly> references, string scope, string topLevel)
    {
        for (int depth = 0; depth < 8 && references.TryGetValue(scope, out ReferenceAssembly? reference); depth++)
        {
            if (!reference.Forwarders.TryGetValue(topLevel, out AssemblyIdentity? to))
            {
                return false;
            }

            if (!s_checked.Contains(to.Name))
            {
                return true;
            }

            scope = to.Name;
        }

        return false;
    }

    private static string? Scope(MetadataReader reader, TypeReferenceHandle handle)
    {
        TypeReference type = reader.GetTypeReference(handle);
        return type.ResolutionScope.Kind switch
        {
            HandleKind.AssemblyReference => reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name),
            HandleKind.TypeReference => Scope(reader, (TypeReferenceHandle)type.ResolutionScope),
            _ => null,
        };
    }

    private static TypeReferenceHandle? ParentType(MetadataReader reader, EntityHandle parent)
    {
        switch (parent.Kind)
        {
            case HandleKind.TypeReference:
                return (TypeReferenceHandle)parent;
            case HandleKind.TypeSpecification:
                BlobReader blob = reader.GetBlobReader(reader.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);
                if (blob.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance)
                {
                    blob.ReadSignatureTypeCode();
                    EntityHandle generic = blob.ReadTypeHandle();
                    return generic.Kind == HandleKind.TypeReference ? (TypeReferenceHandle)generic : null;
                }

                return null;
            default:
                return null;
        }
    }

    /// <summary>The public types of the targets (nested ones as Outer+Inner) and their members by name and signature.</summary>
    private sealed class TargetIndex
    {
        public readonly Dictionary<string, (MetadataReader Reader, TypeDefinitionHandle Handle)> Types = new(StringComparer.Ordinal);

        // The .NET runtime's types (the one this tool runs on), for members that targets' types inherit from them
        // (Component.Dispose, Object.ToString).
        private readonly Dictionary<string, (MetadataReader Reader, TypeDefinitionHandle Handle)> _context = new(StringComparer.Ordinal);
        private readonly List<PEReader> _keep = new();

        public TargetIndex(IReadOnlyList<string> targets)
        {
            foreach (string path in targets)
            {
                Add(path, Types);
            }

            foreach (string path in Directory.GetFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "*.dll"))
            {
                Add(path, _context);
            }
        }

        private void Add(string path, Dictionary<string, (MetadataReader Reader, TypeDefinitionHandle Handle)> types)
        {
            var pe = new PEReader(File.OpenRead(path));
            try
            {
                if (!pe.HasMetadata || !pe.GetMetadataReader().IsAssembly)
                {
                    pe.Dispose();
                    return;
                }
            }
            catch (BadImageFormatException)
            {
                pe.Dispose();
                return;
            }

            _keep.Add(pe);
            MetadataReader reader = pe.GetMetadataReader();
            foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
            {
                types.TryAdd(NameProvider.FullName(reader, handle), (reader, handle));
            }
        }

        public bool HasMember(string typeName, string name, string signature)
        {
            for (int depth = 0; depth < 32 && (Types.TryGetValue(typeName, out var entry) || _context.TryGetValue(typeName, out entry)); depth++)
            {
                (MetadataReader reader, TypeDefinitionHandle handle) = entry;
                TypeDefinition type = reader.GetTypeDefinition(handle);
                var provider = new NameProvider();
                foreach (MethodDefinitionHandle m in type.GetMethods())
                {
                    MethodDefinition method = reader.GetMethodDefinition(m);
                    if (reader.StringComparer.Equals(method.Name, name) && NameProvider.Method(method.DecodeSignature(provider, null)) == signature)
                    {
                        return true;
                    }
                }

                foreach (FieldDefinitionHandle f in type.GetFields())
                {
                    FieldDefinition field = reader.GetFieldDefinition(f);
                    if (reader.StringComparer.Equals(field.Name, name) && field.DecodeSignature(provider, null) == signature)
                    {
                        return true;
                    }
                }

                // Members of a base type (a reference through a derived type).
                string? baseName = type.BaseType.Kind switch
                {
                    _ when type.BaseType.IsNil => null,
                    HandleKind.TypeDefinition => NameProvider.FullName(reader, (TypeDefinitionHandle)type.BaseType),
                    HandleKind.TypeReference => NameProvider.FullName(reader, (TypeReferenceHandle)type.BaseType),
                    HandleKind.TypeSpecification => provider.GetTypeFromSpecification(reader, null, (TypeSpecificationHandle)type.BaseType, 0) is { } spec ? spec.Split('<')[0] : null,
                    _ => null,
                };
                if (baseName is null)
                {
                    return false;
                }

                typeName = baseName;
            }

            // A base type that could not be found (neither in the targets nor in the .NET runtime): not checked.
            return !Types.ContainsKey(typeName) && !_context.ContainsKey(typeName);
        }
    }

    /// <summary>Type names without assemblies, so that a reference through a facade matches the target's definition.</summary>
    private sealed class NameProvider : ISignatureTypeProvider<string, object?>
    {
        public static string Method(MethodSignature<string> signature)
            => $"{(signature.GenericParameterCount > 0 ? $"``{signature.GenericParameterCount}" : string.Empty)}({string.Join(", ", signature.ParameterTypes)}) : {signature.ReturnType}";

        public static string FullName(MetadataReader reader, TypeReferenceHandle handle)
        {
            TypeReference type = reader.GetTypeReference(handle);
            string name = reader.GetString(type.Name);
            return type.ResolutionScope.Kind == HandleKind.TypeReference
                ? FullName(reader, (TypeReferenceHandle)type.ResolutionScope) + "+" + name
                : Names.Full(reader.GetString(type.Namespace), name);
        }

        public static string TopLevelName(MetadataReader reader, TypeReferenceHandle handle)
        {
            TypeReference type = reader.GetTypeReference(handle);
            return type.ResolutionScope.Kind == HandleKind.TypeReference
                ? TopLevelName(reader, (TypeReferenceHandle)type.ResolutionScope)
                : Names.Full(reader.GetString(type.Namespace), reader.GetString(type.Name));
        }

        public static string FullName(MetadataReader reader, TypeDefinitionHandle handle)
        {
            TypeDefinition type = reader.GetTypeDefinition(handle);
            string name = reader.GetString(type.Name);
            TypeDefinitionHandle declaring = type.GetDeclaringType();
            return declaring.IsNil ? Names.Full(reader.GetString(type.Namespace), name) : FullName(reader, declaring) + "+" + name;
        }

        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();

        public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle handle, byte rawTypeKind) => FullName(r, handle);

        public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle handle, byte rawTypeKind) => FullName(r, handle);

        public string GetTypeFromSpecification(MetadataReader r, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => r.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public string GetSZArrayType(string elementType) => elementType + "[]";

        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', shape.Rank - 1) + "]";

        public string GetByReferenceType(string elementType) => elementType + "&";

        public string GetPointerType(string elementType) => elementType + "*";

        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => $"{genericType}<{string.Join(", ", typeArguments)}>";

        public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;

        public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;

        public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr" + Method(signature);

        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;

        public string GetPinnedType(string elementType) => elementType;

        public string GetTypeFromSerializedName(string name) => name;

        public PrimitiveTypeCode GetUnderlyingEnumType(string type) => PrimitiveTypeCode.Int32;

        public bool IsSystemType(string type) => type == "System.Type";
    }
}
