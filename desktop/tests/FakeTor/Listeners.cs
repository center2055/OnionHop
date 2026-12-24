using System.Net;
using System.Net.Sockets;
using FakeTor.Configuration;
using FakeTor.Control;
using FakeTor.Socks;

namespace FakeTor;

/// <summary>The open ports of one FakeTor. They follow the options, also when a controller changes them.</summary>
internal sealed class Listeners(FakeTorProcess tor)
{
    private readonly List<(PortLine Line, Socket Socket)> _open = [];
    private bool _accepting;
    private bool _isOver;

    public IReadOnlyList<EndPoint> Addresses(string kind)
    {
        lock (tor.Gate)
            return [.. _open.Where(port => port.Line.Kind == kind).Select(port => port.Socket.LocalEndPoint!)];
    }

    /// <summary>
    /// Opens what the options name and closes what they no longer name. An open port that still fits stays as it is, with its old flags.
    /// As in Tor the old ports are closed even if a new one can not be opened.
    /// </summary>
    public void Update()
    {
        lock (tor.Gate)
        {
            // A controller may still send a change while FakeTor ends. It must not open a port that nobody closes.
            if (_isOver)
                return;
            bool isOff = tor.Options.IsOn("DisableNetwork");
            List<PortLine> missing = isOff ? [.. tor.Config.ControlPorts] : [.. tor.Config.SocksPorts, .. tor.Config.ControlPorts];
            var old = _open.Where(port => missing.Find(line => Fits(port, line)) is not { } line || !missing.Remove(line)).ToList();
            var opened = missing.ConvertAll(TryOpen);
            foreach (var port in old)
            {
                tor.Log.Notice($"Closing no-longer-configured {port.Line.Kind} listener on {port.Socket.LocalEndPoint}");
                Close(port);
            }
            if (opened.Contains(null))
            {
                foreach (var port in _open.Where(port => opened.Contains(port.Socket)).ToList())
                    Close(port);
                throw new RefusedException(Refusal.PortInUse, "Failed to bind one of the listener ports.");
            }
            if (isOff)
                tor.Log.Notice("DisableNetwork is set. Tor will not make or accept non-control network connections. Shutting down all existing connections.");
        }
    }

    public void StartAccepting()
    {
        lock (tor.Gate)
        {
            _accepting = true;
            foreach (var (line, socket) in _open)
                tor.Tasks.Run(cancel => AcceptAsync(line, socket, cancel));
        }
    }

    public void CloseAll()
    {
        lock (tor.Gate)
        {
            _isOver = true;
            foreach (var port in _open.ToList())
                Close(port);
        }
    }

    /// <summary>Null if another program has the port.</summary>
    private Socket? TryOpen(PortLine line)
    {
        tor.Log.Notice($"Opening {line.Kind} listener on {line.Address}");
        var protocol = line.Address is IPEndPoint ? ProtocolType.Tcp : ProtocolType.Unspecified;
        var socket = new Socket(line.Address.AddressFamily, SocketType.Stream, protocol);
        try
        {
            if (line.Address is UnixDomainSocketEndPoint)
                File.Delete(line.Address.ToString()!);
            else if (OperatingSystem.IsWindows())
                socket.ExclusiveAddressUse = true;
            socket.Bind(line.Address);
            socket.Listen();
        }
        catch (SocketException)
        {
            socket.Dispose();
            string words = OperatingSystem.IsWindows() ? "Address already in use [WSAEADDRINUSE ]" : "Address already in use";
            tor.Log.Warn($"Could not bind to {line.Address}: {words}. Is Tor already running?");
            return null;
        }
        if (line.Address is IPEndPoint { Port: 0 })
            tor.Log.Notice($"{line.Kind} listener listening on port {((IPEndPoint)socket.LocalEndPoint!).Port}.");
        tor.Log.Notice($"Opened {line.Kind} listener connection (ready) on {socket.LocalEndPoint}");
        _open.Add((line, socket));
        if (_accepting)
            tor.Tasks.Run(cancel => AcceptAsync(line, socket, cancel));
        return socket;
    }

    private void Close((PortLine Line, Socket Socket) port)
    {
        port.Socket.Dispose();
        _open.Remove(port);
    }

    private async Task AcceptAsync(PortLine line, Socket listener, CancellationToken cancel)
    {
        while (true)
        {
            Socket client;
            try
            {
                client = await listener.AcceptAsync(cancel);
            }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionAborted)
            {
                // This one left before it was heard. The next one still wants an answer.
                continue;
            }
            if (line.Kind == "Socks")
                tor.Tasks.Run(stop => new SocksSession(tor, client, line).RunAsync(stop));
            else
                tor.Tasks.Run(stop => new ControlSession(tor, client).RunAsync(stop));
        }
    }

    /// <summary>"auto" takes any port that is open already.</summary>
    private static bool Fits((PortLine Line, Socket Socket) port, PortLine wanted) =>
        port.Line.Kind == wanted.Kind
        && (wanted.Address is IPEndPoint { Port: 0 } auto
            ? port.Socket.LocalEndPoint is IPEndPoint open && open.Address.Equals(auto.Address)
            : Equals(port.Socket.LocalEndPoint, wanted.Address));
}
