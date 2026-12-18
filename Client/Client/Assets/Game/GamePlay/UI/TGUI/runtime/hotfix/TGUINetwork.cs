using Event;

static class TGUINetwork
{
    [Event]
    static void RefreshAfterReconnect(EC_NetworkReconnected _) => Game.UI?.Refresh();

    [Event]
    static void Message(EC_MessageReceived e)
    {
        if (!string.IsNullOrEmpty(e.message.error)) Box.Tips(e.message.error);
    }
}
