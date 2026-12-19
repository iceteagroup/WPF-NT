// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Platform.DBus;

/// <summary>A D-Bus object path (type code <c>o</c>).</summary>
internal readonly record struct ObjectPath(string Value)
{
    public override string ToString() => Value;
}

/// <summary>A D-Bus type signature value (type code <c>g</c>).</summary>
internal readonly record struct Signature(string Value)
{
    public override string ToString() => Value;
}

/// <summary>A D-Bus variant (type code <c>v</c>): a value with its signature.</summary>
internal sealed record Variant(string Signature, object Value)
{
    public override string ToString() => $"<{Signature}>{Value}";
}

/// <summary>A D-Bus error reply, or a protocol failure.</summary>
internal sealed class DBusException : Exception
{
    public DBusException(string name, string message)
        : base(message) => ErrorName = name;

    /// <summary>Gets the D-Bus error name, such as <c>org.freedesktop.DBus.Error.UnknownMethod</c>.</summary>
    public string ErrorName { get; }
}

/// <summary>D-Bus message types.</summary>
internal enum DBusMessageType : byte
{
    Invalid = 0,
    MethodCall = 1,
    MethodReturn = 2,
    Error = 3,
    Signal = 4,
}

/// <summary>Helpers for D-Bus type signatures.</summary>
internal static class SignatureParser
{
    /// <summary>The length of the single complete type starting at <paramref name="index"/>.</summary>
    public static int CompleteTypeLength(string signature, int index)
    {
        char c = signature[index];
        switch (c)
        {
            case 'a':
                return 1 + CompleteTypeLength(signature, index + 1);
            case '(':
            case '{':
            {
                char close = c == '(' ? ')' : '}';
                int i = index + 1;
                while (signature[i] != close)
                {
                    i += CompleteTypeLength(signature, i);
                }

                return i - index + 1;
            }

            default:
                if ("ybnqiuxtdsogvh".IndexOf(c, StringComparison.Ordinal) < 0)
                {
                    throw new DBusException("org.freedesktop.DBus.Error.InvalidSignature", $"Invalid signature '{signature}'.");
                }

                return 1;
        }
    }

    /// <summary>The alignment of a type code.</summary>
    public static int Alignment(char code) => code switch
    {
        'y' or 'g' or 'v' => 1,
        'n' or 'q' => 2,
        'b' or 'i' or 'u' or 's' or 'o' or 'a' or 'h' => 4,
        'x' or 't' or 'd' or '(' or '{' => 8,
        _ => 1,
    };

    /// <summary>Splits a signature into its complete types.</summary>
    public static string[] Split(string signature)
    {
        var types = new System.Collections.Generic.List<string>();
        for (int i = 0; i < signature.Length;)
        {
            int length = CompleteTypeLength(signature, i);
            types.Add(signature.Substring(i, length));
            i += length;
        }

        return types.ToArray();
    }
}
