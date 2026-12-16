using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

public class STCP : SBaseNet
{
    readonly TcpClient client;
    NetworkStream stream;

    public STCP(IPEndPoint ip, CommandFormat format = CommandFormat.Int32) : base(ip, format)
    {
        client = new TcpClient(ip.AddressFamily) { NoDelay = true };
    }

    public STCP(TcpClient tcp, CommandFormat format = CommandFormat.Int32)
        : base((IPEndPoint)tcp.Client.RemoteEndPoint, format, true)
    {
        client = tcp;
        client.NoDelay = true;
        stream = client.GetStream();
    }

    public override ServerType serverType => ServerType.TCP;

    protected override async Task OpenAsync()
    {
        await client.ConnectAsync(IP.Address, IP.Port).ConfigureAwait(false);
        stream = client.GetStream();
    }

    protected override async Task<int> ReadAsync(byte[] buffer)
    {
        int offset = 0, length = 2;
        while (offset < length)
        {
            int n = await stream.ReadAsync(buffer, offset, length - offset).ConfigureAwait(false);
            if (n == 0)
            {
                if (offset == 0) return 0;
                throw new EndOfStreamException("Incomplete TCP packet.");
            }
            offset += n;
            if (offset == 2)
            {
                length = MessageCodec.FrameLength(buffer);
                if (length <= 2 || length > buffer.Length) throw new InvalidDataException($"Invalid TCP length: {length}.");
            }
        }
        return length;
    }

    protected override Task WriteAsync(byte[] packet) => stream.WriteAsync(packet, 0, packet.Length);
    protected override void CloseTransport() => client.Dispose();
}
