namespace Event
{
    public class EC_NetworkError { public int code; }
    public class EC_NetworkDisconnected { }
    public class EC_NetworkReconnected { }
    public class EC_MessageQueued { public Message message; }
    public class EC_MessageReceived { public Message message; }
}
