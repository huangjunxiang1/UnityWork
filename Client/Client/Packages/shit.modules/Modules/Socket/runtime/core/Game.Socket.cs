using Event;

public sealed partial class Game
{
    public static SocketManager Socket { get; private set; }

    [Event(-200)]
    static void InitializeSocket(EC_Initialize _)
    {
        MessageParser.Parse(Types.types);
        Socket = new SocketManager();
    }

    [Event(-100)]
    static void ReleaseSocket(EC_WorldDisposed _)
    {
        var socket = Socket;
        Socket = null;
        socket?.Dispose();
    }
}
