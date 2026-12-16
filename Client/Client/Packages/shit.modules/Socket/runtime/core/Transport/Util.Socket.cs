using System.Net;

public static partial class Util
{
    public static IPEndPoint ToIPEndPoint(string host, int port) => new(IPAddress.Parse(host), port);

    public static IPEndPoint ToIPEndPoint(string address)
    {
        int separator = address.LastIndexOf(':');
        if (separator <= 0) throw new System.FormatException("Expected an IP address and port.");
        return ToIPEndPoint(address[..separator].Trim('[', ']'), int.Parse(address[(separator + 1)..]));
    }
}
