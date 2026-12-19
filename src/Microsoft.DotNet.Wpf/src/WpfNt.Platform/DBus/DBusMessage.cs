// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace WpfNt.Platform.DBus;

/// <summary>A D-Bus message: header fields and a marshalled body.</summary>
internal sealed class DBusMessage
{
    public const byte NoReplyExpected = 1;

    private object?[]? _values;

    public DBusMessageType Type { get; init; }

    public byte Flags { get; init; }

    public uint Serial { get; set; }

    public uint ReplySerial { get; init; }

    public string? Path { get; init; }

    public string? Interface { get; init; }

    public string? Member { get; init; }

    public string? ErrorName { get; init; }

    public string? Destination { get; set; }

    public string? Sender { get; set; }

    public string Signature { get; init; } = string.Empty;

    public byte[] Body { get; init; } = Array.Empty<byte>();

    public bool BigEndian { get; init; }

    /// <summary>Gets the body's values (see <see cref="DBusWriter"/> for their types).</summary>
    public object?[] Values
    {
        get
        {
            if (_values is null)
            {
                var reader = new DBusReader(Body, BigEndian);
                _values = reader.ReadAll(Signature);
            }

            return _values;
        }
    }

    public override string ToString() =>
        $"{Type} {Interface}.{Member} {Path} serial={Serial} reply={ReplySerial} sig={Signature} {ErrorName} from={Sender} to={Destination}";

    public static DBusMessage MethodCall(string? destination, string path, string? @interface, string member, string signature = "", params object?[] args) =>
        new()
        {
            Type = DBusMessageType.MethodCall,
            Destination = destination,
            Path = path,
            Interface = @interface,
            Member = member,
            Signature = signature,
            Body = Marshal(signature, args),
        };

    public static DBusMessage Signal(string path, string @interface, string member, string signature = "", params object?[] args) =>
        new()
        {
            Type = DBusMessageType.Signal,
            Path = path,
            Interface = @interface,
            Member = member,
            Signature = signature,
            Body = Marshal(signature, args),
        };

    public static DBusMessage Return(DBusMessage call, string signature = "", params object?[] args) =>
        new()
        {
            Type = DBusMessageType.MethodReturn,
            ReplySerial = call.Serial,
            Destination = call.Sender,
            Signature = signature,
            Body = Marshal(signature, args),
            Flags = NoReplyExpected,
        };

    public static DBusMessage Error(DBusMessage call, string name, string text) =>
        new()
        {
            Type = DBusMessageType.Error,
            ReplySerial = call.Serial,
            Destination = call.Sender,
            ErrorName = name,
            Signature = "s",
            Body = Marshal("s", new object?[] { text }),
            Flags = NoReplyExpected,
        };

    private static byte[] Marshal(string signature, object?[] args)
    {
        if (signature.Length == 0)
        {
            return Array.Empty<byte>();
        }

        // A single struct passed as its fields (params expands an object[]).
        if (args.Length != 1 && SignatureParser.CompleteTypeLength(signature, 0) == signature.Length)
        {
            args = new object?[] { args };
        }

        var writer = new DBusWriter();
        writer.WriteAll(signature, args);
        return writer.ToArray();
    }

    /// <summary>Serializes the message (little endian).</summary>
    public byte[] Serialize()
    {
        var fields = new List<object?>();
        void Field(byte code, string signature, object? value)
        {
            if (value is not null)
            {
                fields.Add(new object?[] { code, new Variant(signature, value) });
            }
        }

        Field(1, "o", Path is null ? null : new ObjectPath(Path));
        Field(2, "s", Interface);
        Field(3, "s", Member);
        Field(4, "s", ErrorName);
        Field(5, "u", ReplySerial == 0 ? null : ReplySerial);
        Field(6, "s", Destination);
        Field(7, "s", Sender);
        Field(8, "g", Signature.Length == 0 ? null : new Signature(Signature));

        var writer = new DBusWriter();
        writer.WriteByte((byte)'l');
        writer.WriteByte((byte)Type);
        writer.WriteByte(Flags);
        writer.WriteByte(1);
        writer.WriteUInt32((uint)Body.Length);
        writer.WriteUInt32(Serial);
        writer.Write("a(yv)", fields);
        writer.Align(8);
        byte[] result = new byte[writer.Length + Body.Length];
        writer.Span.CopyTo(result);
        Body.CopyTo(result, writer.Length);
        return result;
    }

    /// <summary>The total length of a message from its first 16 bytes.</summary>
    public static int MessageLength(ReadOnlySpan<byte> fixedHeader)
    {
        bool big = fixedHeader[0] == (byte)'B';
        uint bodyLength = big ? BinaryPrimitives.ReadUInt32BigEndian(fixedHeader[4..]) : BinaryPrimitives.ReadUInt32LittleEndian(fixedHeader[4..]);
        uint fieldsLength = big ? BinaryPrimitives.ReadUInt32BigEndian(fixedHeader[12..]) : BinaryPrimitives.ReadUInt32LittleEndian(fixedHeader[12..]);
        long header = 16 + fieldsLength;
        header += (8 - (header % 8)) % 8;
        long total = header + bodyLength;
        if (total > 128L * 1024 * 1024)
        {
            throw new DBusException("org.freedesktop.DBus.Error.LimitsExceeded", "D-Bus message too large.");
        }

        return (int)total;
    }

    /// <summary>Parses a complete message.</summary>
    public static DBusMessage Parse(byte[] data)
    {
        bool big = data[0] == (byte)'B';
        var reader = new DBusReader(data, big);
        reader.Position = 1;
        var type = (DBusMessageType)reader.ReadByte();
        byte flags = reader.ReadByte();
        reader.ReadByte();
        uint bodyLength = reader.ReadUInt32();
        uint serial = reader.ReadUInt32();
        var fields = (List<object?>)reader.Read("a(yv)")!;
        reader.Align(8);
        string? path = null, iface = null, member = null, error = null, destination = null, sender = null, signature = null;
        uint replySerial = 0;
        foreach (object? f in fields)
        {
            var field = (object?[])f!;
            object value = ((Variant)field[1]!).Value;
            switch ((byte)field[0]!)
            {
                case 1: path = value.ToString(); break;
                case 2: iface = (string)value; break;
                case 3: member = (string)value; break;
                case 4: error = (string)value; break;
                case 5: replySerial = (uint)value; break;
                case 6: destination = (string)value; break;
                case 7: sender = (string)value; break;
                case 8: signature = value.ToString(); break;
            }
        }

        byte[] body = data.AsSpan(reader.Position, (int)bodyLength).ToArray();
        return new DBusMessage
        {
            Type = type,
            Flags = flags,
            Serial = serial,
            ReplySerial = replySerial,
            Path = path,
            Interface = iface,
            Member = member,
            ErrorName = error,
            Destination = destination,
            Sender = sender,
            Signature = signature ?? string.Empty,
            Body = body,
            BigEndian = big,
        };
    }
}
