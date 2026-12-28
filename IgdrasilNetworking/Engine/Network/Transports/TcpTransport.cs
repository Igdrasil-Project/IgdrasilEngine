using System.Net;
using System.Net.Sockets;

namespace IgdrasilEngine.Engine.Network.Transports;

public class TcpTransport : ITransport
{
    public static int BufferSize { get; set; } = 1024;

    private readonly object _gate = new();
    private volatile TcpClient? _client;
    private TcpListener? _listener;

    public void StartServer(int port)
    {
        lock (_gate)
        {
            if (_client != null || _listener != null) return;
            var listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            _listener = listener;
            new Thread(() => ReceiveClients(listener)).Start();
        }
    }

    private void ReceiveClients(TcpListener listener)
    {
        var buffer = new byte[BufferSize];
        List<TcpClient> clients = [];
        try
        {
            while (true)
            {
                lock (_gate)
                {
                    if (_listener != listener) return;
                    if (listener.Pending())
                        clients.Add(listener.AcceptTcpClient());
                }
                foreach (var client in clients)
                    ReceiveMessage(client, ((IPEndPoint)client.Client.RemoteEndPoint!).Address.ToString(), buffer);
            }
        }
        finally
        {
            foreach (var client in clients) client.Dispose();
        }
    }

    public void StartClient(string address, int port)
    {
        lock (_gate)
        {
            if (_listener != null || _client != null) return;
            var client = new TcpClient(address, port);
            _client = client;
            new Thread(() =>
            {
                // Only this receiver disposes its socket. A restart publishes a different client.
                using (client)
                {
                    var buffer = new byte[BufferSize];
                    while (_client == client)
                        ReceiveMessage(client, address, buffer);
                }
            }).Start();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _client = null;
            _listener?.Stop();
            _listener = null;
        }
    }

    private void ReceiveMessage(TcpClient client, string address, byte[] buffer)
    {
        var stream = client.GetStream();
        if (!stream.DataAvailable) return;
        var size = stream.Read(buffer);
        if (size <= 0) return;
        OnDataReceived?.Invoke(
            address,
            buffer[..size], 
            bytes => Send(client, bytes)
        );
    }
    public bool Send(byte[] data)
    {
        if (_client is { } client)
        {
            Send(client, data);
            return true;
        }
        if (_listener != null)
        {
            // TODO: Multicast message
            return true;
        }
        return false;
    }

    private static void Send(TcpClient client, byte[] data)
    {
        var stream = client.GetStream();
        stream.Write(data, 0, data.Length);
        stream.Flush();
    }

    public event Action<string, byte[], Action<byte[]>>? OnDataReceived;

    public void Dispose() => Stop();
}
