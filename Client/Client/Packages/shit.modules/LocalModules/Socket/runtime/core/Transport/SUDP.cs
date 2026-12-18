using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

public class SUDP : SBaseNet
{
    readonly Socket socket;

    public SUDP(IPEndPoint ip, CommandFormat format = CommandFormat.Int32) : base(ip, format)
    {
        socket = new Socket(ip.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
    }

    public SUDP(UdpClient udp, CommandFormat format = CommandFormat.Int32)
        : base((IPEndPoint)udp.Client.RemoteEndPoint, format, true)
    {
        socket = udp.Client;
    }

    public override ServerType serverType => ServerType.UDP;
    protected override Task OpenAsync() => socket.ConnectAsync(IP);
    protected override Task<int> ReadAsync(byte[] buffer) =>
        socket.ReceiveAsync(new ArraySegment<byte>(buffer), SocketFlags.None);

    protected override async Task WriteAsync(byte[] packet)
    {
        int sent = await socket.SendAsync(new ArraySegment<byte>(packet), SocketFlags.None).ConfigureAwait(false);
        if (sent != packet.Length) throw new IOException("Incomplete UDP datagram.");
    }

    protected override void CloseTransport() => socket.Dispose();
}
