// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;

namespace WpfNt.Platform.DBus;

/// <summary>
/// Writes D-Bus values (little endian) driven by their signature. Values: integers, <see cref="bool"/>,
/// <see cref="double"/>, <see cref="string"/>, <see cref="ObjectPath"/>, <see cref="Signature"/>, <see cref="Variant"/>
/// (or any value, whose signature is then inferred), structs as <c>object[]</c> or tuples, arrays as enumerables and
/// dictionaries as <see cref="IDictionary"/> or enumerables of key/value pairs.
/// </summary>
internal sealed class DBusWriter
{
    private byte[] _buffer = new byte[256];

    public int Length { get; private set; }

    public byte[] ToArray() => _buffer.AsSpan(0, Length).ToArray();

    public ReadOnlySpan<byte> Span => _buffer.AsSpan(0, Length);

    private Span<byte> Grow(int count)
    {
        if (Length + count > _buffer.Length)
        {
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, Length + count));
        }

        Span<byte> span = _buffer.AsSpan(Length, count);
        Length += count;
        return span;
    }

    public void Align(int alignment)
    {
        int pad = (alignment - (Length % alignment)) % alignment;
        Grow(pad).Clear();
    }

    public void WriteByte(byte value) => Grow(1)[0] = value;

    public void WriteUInt32(uint value)
    {
        Align(4);
        BinaryPrimitives.WriteUInt32LittleEndian(Grow(4), value);
    }

    public void WriteInt32(int value) => WriteUInt32(unchecked((uint)value));

    public void SetUInt32(int position, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(position, 4), value);

    public void WriteString(string value)
    {
        int count = Encoding.UTF8.GetByteCount(value);
        WriteUInt32((uint)count);
        Encoding.UTF8.GetBytes(value, Grow(count));
        WriteByte(0);
    }

    public void WriteSignature(string value)
    {
        int count = Encoding.UTF8.GetByteCount(value);
        WriteByte((byte)count);
        Encoding.UTF8.GetBytes(value, Grow(count));
        WriteByte(0);
    }

    /// <summary>Writes values for each complete type of <paramref name="signature"/>.</summary>
    public void WriteAll(string signature, IReadOnlyList<object?> values)
    {
        string[] types = SignatureParser.Split(signature);
        if (types.Length != values.Count)
        {
            throw new ArgumentException($"Signature '{signature}' needs {types.Length} values, got {values.Count}.");
        }

        for (int i = 0; i < types.Length; i++)
        {
            Write(types[i], values[i]);
        }
    }

    /// <summary>Writes one value of a single complete type.</summary>
    public void Write(string type, object? value)
    {
        switch (type[0])
        {
            case 'y':
                WriteByte(Convert.ToByte(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case 'b':
                WriteUInt32(value is true ? 1u : 0u);
                break;
            case 'n':
                Align(2);
                BinaryPrimitives.WriteInt16LittleEndian(Grow(2), Convert.ToInt16(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case 'q':
                Align(2);
                BinaryPrimitives.WriteUInt16LittleEndian(Grow(2), Convert.ToUInt16(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case 'i':
                WriteInt32(Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case 'u':
            case 'h':
                WriteUInt32(Convert.ToUInt32(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case 'x':
                Align(8);
                BinaryPrimitives.WriteInt64LittleEndian(Grow(8), Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case 't':
                Align(8);
                BinaryPrimitives.WriteUInt64LittleEndian(Grow(8), Convert.ToUInt64(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case 'd':
                Align(8);
                BinaryPrimitives.WriteDoubleLittleEndian(Grow(8), Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case 's':
            case 'o':
                WriteString(value?.ToString() ?? string.Empty);
                break;
            case 'g':
                WriteSignature(value?.ToString() ?? string.Empty);
                break;
            case 'v':
            {
                Variant variant = value as Variant ?? new Variant(InferSignature(value), value!);
                WriteSignature(variant.Signature);
                Write(variant.Signature, variant.Value);
                break;
            }

            case '(':
            {
                Align(8);
                IReadOnlyList<object?> fields = Fields(value);
                WriteAll(type[1..^1], fields);
                break;
            }

            case 'a':
                WriteArray(type[1..], value);
                break;
            default:
                throw new ArgumentException($"Unsupported D-Bus type '{type}'.");
        }
    }

    private void WriteArray(string element, object? value)
    {
        WriteUInt32(0);
        int lengthPosition = Length - 4;
        Align(SignatureParser.Alignment(element[0]));
        int start = Length;
        if (element[0] == '{')
        {
            string[] kv = SignatureParser.Split(element[1..^1]);
            foreach ((object? key, object? item) in Pairs(value))
            {
                Align(8);
                Write(kv[0], key);
                Write(kv[1], item);
            }
        }
        else if (value is not null)
        {
            foreach (object? item in (IEnumerable)value)
            {
                Write(element, item);
            }
        }

        SetUInt32(lengthPosition, (uint)(Length - start));
    }

    private static IEnumerable<(object? Key, object? Value)> Pairs(object? value)
    {
        if (value is null)
        {
            yield break;
        }

        if (value is IDictionary dictionary)
        {
            foreach (DictionaryEntry entry in dictionary)
            {
                yield return (entry.Key, entry.Value);
            }

            yield break;
        }

        foreach (object? item in (IEnumerable)value)
        {
            switch (item)
            {
                case object[] { Length: 2 } pair:
                    yield return (pair[0], pair[1]);
                    break;
                case ITuple { Length: 2 } tuple:
                    yield return (tuple[0], tuple[1]);
                    break;
                default:
                    var type = item!.GetType();
                    yield return (type.GetProperty("Key")!.GetValue(item), type.GetProperty("Value")!.GetValue(item));
                    break;
            }
        }
    }

    private static IReadOnlyList<object?> Fields(object? value) => value switch
    {
        object?[] array => array,
        ITuple tuple => ToList(tuple),
        _ => throw new ArgumentException("A D-Bus struct needs an object[] or a tuple."),
    };

    private static List<object?> ToList(ITuple tuple)
    {
        var list = new List<object?>(tuple.Length);
        for (int i = 0; i < tuple.Length; i++)
        {
            list.Add(tuple[i]);
        }

        return list;
    }

    /// <summary>The signature of a value written as a variant.</summary>
    public static string InferSignature(object? value) => value switch
    {
        null => "s",
        string => "s",
        bool => "b",
        byte => "y",
        short => "n",
        ushort => "q",
        int => "i",
        uint => "u",
        long => "x",
        ulong => "t",
        double or float => "d",
        ObjectPath => "o",
        Signature => "g",
        Variant => "v",
        _ => throw new ArgumentException($"Cannot infer a D-Bus signature for {value.GetType()}."),
    };
}

/// <summary>Reads D-Bus values driven by their signature (see <see cref="DBusWriter"/> for the representation).</summary>
internal ref struct DBusReader
{
    private readonly ReadOnlySpan<byte> _data;
    private readonly bool _bigEndian;

    public DBusReader(ReadOnlySpan<byte> data, bool bigEndian)
    {
        _data = data;
        _bigEndian = bigEndian;
        Position = 0;
    }

    public int Position { get; set; }

    public void Align(int alignment) => Position += (alignment - (Position % alignment)) % alignment;

    private ReadOnlySpan<byte> Take(int count)
    {
        if (Position + count > _data.Length)
        {
            throw new DBusException("org.freedesktop.DBus.Error.InvalidArgs", "D-Bus message truncated.");
        }

        ReadOnlySpan<byte> span = _data.Slice(Position, count);
        Position += count;
        return span;
    }

    public byte ReadByte() => Take(1)[0];

    public uint ReadUInt32()
    {
        Align(4);
        ReadOnlySpan<byte> s = Take(4);
        return _bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(s) : BinaryPrimitives.ReadUInt32LittleEndian(s);
    }

    public string ReadString()
    {
        int count = (int)ReadUInt32();
        string value = Encoding.UTF8.GetString(Take(count));
        Take(1);
        return value;
    }

    public string ReadSignature()
    {
        int count = ReadByte();
        string value = Encoding.UTF8.GetString(Take(count));
        Take(1);
        return value;
    }

    public object?[] ReadAll(string signature)
    {
        string[] types = SignatureParser.Split(signature);
        object?[] values = new object?[types.Length];
        for (int i = 0; i < types.Length; i++)
        {
            values[i] = Read(types[i]);
        }

        return values;
    }

    public object? Read(string type)
    {
        switch (type[0])
        {
            case 'y':
                return ReadByte();
            case 'b':
                return ReadUInt32() != 0;
            case 'n':
            {
                Align(2);
                ReadOnlySpan<byte> s = Take(2);
                return _bigEndian ? BinaryPrimitives.ReadInt16BigEndian(s) : BinaryPrimitives.ReadInt16LittleEndian(s);
            }

            case 'q':
            {
                Align(2);
                ReadOnlySpan<byte> s = Take(2);
                return _bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(s) : BinaryPrimitives.ReadUInt16LittleEndian(s);
            }

            case 'i':
                return unchecked((int)ReadUInt32());
            case 'u':
            case 'h':
                return ReadUInt32();
            case 'x':
            {
                Align(8);
                ReadOnlySpan<byte> s = Take(8);
                return _bigEndian ? BinaryPrimitives.ReadInt64BigEndian(s) : BinaryPrimitives.ReadInt64LittleEndian(s);
            }

            case 't':
            {
                Align(8);
                ReadOnlySpan<byte> s = Take(8);
                return _bigEndian ? BinaryPrimitives.ReadUInt64BigEndian(s) : BinaryPrimitives.ReadUInt64LittleEndian(s);
            }

            case 'd':
            {
                Align(8);
                ReadOnlySpan<byte> s = Take(8);
                return _bigEndian ? BinaryPrimitives.ReadDoubleBigEndian(s) : BinaryPrimitives.ReadDoubleLittleEndian(s);
            }

            case 's':
                return ReadString();
            case 'o':
                return new ObjectPath(ReadString());
            case 'g':
                return new Signature(ReadSignature());
            case 'v':
            {
                string signature = ReadSignature();
                return new Variant(signature, Read(signature)!);
            }

            case '(':
                Align(8);
                return ReadAll(type[1..^1]);
            case 'a':
            {
                int length = (int)ReadUInt32();
                string element = type[1..];
                Align(SignatureParser.Alignment(element[0]));
                int end = Position + length;
                if (element[0] == '{')
                {
                    string[] kv = SignatureParser.Split(element[1..^1]);
                    var dictionary = new Dictionary<object, object?>();
                    while (Position < end)
                    {
                        Align(8);
                        object key = Read(kv[0])!;
                        dictionary[key] = Read(kv[1]);
                    }

                    return dictionary;
                }

                var list = new List<object?>();
                while (Position < end)
                {
                    list.Add(Read(element));
                }

                return list;
            }

            default:
                throw new DBusException("org.freedesktop.DBus.Error.InvalidSignature", $"Unsupported D-Bus type '{type}'.");
        }
    }
}
