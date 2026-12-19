// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Net.Sockets;
using System.Text;
using WpfNt.Platform.DBus;

namespace WpfNt.Modern.Tests;

/// <summary>
/// A minimal in-process D-Bus daemon for tests (no dbus-daemon needed): a unix socket, SASL accepting EXTERNAL and
/// ANONYMOUS, <c>Hello</c>, <c>RequestName</c>, <c>AddMatch</c> (signals are broadcast to every connection), and
/// routing of method calls and replies by unique or well-known name.
/// </summary>
internal sealed class FakeDBusDaemon : IDisposable
{
    private readonly Socket _listener;
    private readonly string _directory;
    private readonly object _lock = new();
    private readonly Dictionary<string, Client> _names = new();
    private readonly List<Client> _clients = new();
    private int _next;
    private bool _disposed;

    public FakeDBusDaemon()
    {
        _directory = Path.Combine(Path.GetTempPath(), "wpfnt-dbus-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, "bus");
        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listener.Bind(new UnixDomainSocketEndPoint(path));
        _listener.Listen(16);
        Address = "unix:path=" + path + ",guid=0123456789abcdef0123456789abcdef";
        new Thread(Accept) { IsBackground = true, Name = "Fake D-Bus daemon" }.Start();
    }

    public string Address { get; }

    private sealed class Client
    {
        public Socket Socket;
        public NetworkStream Stream;
        public string Name;
        public readonly object WriteLock = new();
    }

    private void Accept()
    {
        while (!_disposed)
        {
            Socket socket;
            try
            {
                socket = _listener.Accept();
            }
            catch (Exception)
            {
                return;
            }

            var client = new Client { Socket = socket, Stream = new NetworkStream(socket, ownsSocket: true) };
            new Thread(() => Serve(client)) { IsBackground = true, Name = "Fake D-Bus client" }.Start();
        }
    }

    private void Serve(Client client)
    {
        try
        {
            if (!Authenticate(client))
            {
                return;
            }

            byte[] fixedHeader = new byte[16];
            while (!_disposed)
            {
                if (!ReadExactly(client.Stream, fixedHeader, 0, 16))
                {
                    break;
                }

                int length = DBusMessage.MessageLength(fixedHeader);
                byte[] data = new byte[length];
                fixedHeader.CopyTo(data, 0);
                if (!ReadExactly(client.Stream, data, 16, length - 16))
                {
                    break;
                }

                Route(client, DBusMessage.Parse(data));
            }
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
        }
        finally
        {
            lock (_lock)
            {
                _clients.Remove(client);
                foreach (string name in _names.Where(n => n.Value == client).Select(n => n.Key).ToList())
                {
                    _names.Remove(name);
                }
            }

            client.Stream.Dispose();
        }
    }

    private static bool Authenticate(Client client)
    {
        byte[] one = new byte[1];
        if (client.Stream.Read(one, 0, 1) != 1 || one[0] != 0)
        {
            return false;
        }

        while (true)
        {
            string line = ReadLine(client.Stream);
            if (line is null)
            {
                return false;
            }

            string reply = line.StartsWith("AUTH EXTERNAL", StringComparison.Ordinal) || line.StartsWith("AUTH ANONYMOUS", StringComparison.Ordinal)
                ? "OK 0123456789abcdef0123456789abcdef"
                : line == "BEGIN" ? null
                : line.StartsWith("AUTH", StringComparison.Ordinal) ? "REJECTED EXTERNAL ANONYMOUS"
                : "ERROR";
            if (reply is null)
            {
                return true;
            }

            byte[] bytes = Encoding.ASCII.GetBytes(reply + "\r\n");
            client.Stream.Write(bytes, 0, bytes.Length);
        }
    }

    private static string ReadLine(Stream stream)
    {
        var line = new StringBuilder();
        while (true)
        {
            int b = stream.ReadByte();
            if (b < 0)
            {
                return null;
            }

            if (b == '\n')
            {
                return line.ToString().TrimEnd('\r');
            }

            line.Append((char)b);
        }
    }

    private static bool ReadExactly(Stream stream, byte[] buffer, int offset, int count)
    {
        while (count > 0)
        {
            int read = stream.Read(buffer, offset, count);
            if (read == 0)
            {
                return false;
            }

            offset += read;
            count -= read;
        }

        return true;
    }

    private static void Write(Client client, DBusMessage message)
    {
        byte[] data = message.Serialize();
        lock (client.WriteLock)
        {
            client.Stream.Write(data, 0, data.Length);
        }
    }

    private uint _serial = 1000;

    private void Reply(Client client, DBusMessage call, string signature = "", params object[] args)
    {
        DBusMessage reply = DBusMessage.Return(call, signature, args);
        reply.Sender = "org.freedesktop.DBus";
        reply.Destination = client.Name;
        reply.Serial = Interlocked.Increment(ref _serial);
        Write(client, reply);
    }

    private void Route(Client sender, DBusMessage message)
    {
        if (message.Destination == "org.freedesktop.DBus")
        {
            switch (message.Member)
            {
                case "Hello":
                    lock (_lock)
                    {
                        sender.Name = ":1." + Interlocked.Increment(ref _next);
                        _names[sender.Name] = sender;
                        _clients.Add(sender);
                    }

                    Reply(sender, message, "s", sender.Name);
                    break;
                case "RequestName":
                    lock (_lock)
                    {
                        _names[(string)message.Values[0]] = sender;
                    }

                    Reply(sender, message, "u", 1u);
                    break;
                case "GetNameOwner":
                    lock (_lock)
                    {
                        Reply(sender, message, "s", _names.TryGetValue((string)message.Values[0], out Client owner) ? owner.Name : string.Empty);
                    }

                    break;
                default:
                    Reply(sender, message);
                    break;
            }

            return;
        }

        message.Sender = sender.Name;
        if (message.Destination is null)
        {
            Client[] clients;
            lock (_lock)
            {
                clients = _clients.Where(c => c != sender).ToArray();
            }

            foreach (Client client in clients)
            {
                Write(client, message);
            }

            return;
        }

        Client target;
        lock (_lock)
        {
            _names.TryGetValue(message.Destination, out target);
        }

        if (target is not null)
        {
            Write(target, message);
        }
        else if (message.Type == DBusMessageType.MethodCall)
        {
            DBusMessage error = DBusMessage.Error(message, "org.freedesktop.DBus.Error.ServiceUnknown", "No such name " + message.Destination);
            error.Sender = "org.freedesktop.DBus";
            error.Serial = Interlocked.Increment(ref _serial);
            Write(sender, error);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _listener.Dispose();
        lock (_lock)
        {
            foreach (Client client in _clients)
            {
                client.Socket.Dispose();
            }
        }

        try
        {
            Directory.Delete(_directory, true);
        }
        catch (IOException)
        {
        }
    }
}
