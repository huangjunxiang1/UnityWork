using Event;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

// Session changes, requests and game events are owned by the Unity thread.
public sealed class SocketManager : IDisposable
{
    sealed class Pending
    {
        internal readonly STask<Message> Task = new();
        internal Type Response;
        internal bool IgnoreError;
    }

    readonly SynchronizationContext context = Game.ThreadSync ?? SynchronizationContext.Current
        ?? throw new InvalidOperationException("Create SocketManager on the game thread.");
    readonly Dictionary<Type, Pending> requests = new();
    readonly Dictionary<long, Pending> calls = new();
    Action<Message> received;
    Action<NetError> failed;
    Action disconnected;
    long generation;
    long rpc;
    bool disposed;
    bool awaitingReconnect;

    public SBaseNet Session { get; private set; }
    TimeSpan requestTimeout = TimeSpan.FromSeconds(30);
    public TimeSpan RequestTimeout
    {
        get => requestTimeout;
        set
        {
            if (value.TotalMilliseconds < 1 || value.TotalMilliseconds > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(value));
            requestTimeout = value;
        }
    }

    public SBaseNet SetSession(SBaseNet session, bool disConnect = true)
    {
        if (disposed) throw new ObjectDisposedException(nameof(SocketManager));
        if (ReferenceEquals(Session, session)) return session;
        return ReplaceSession(session, disConnect);
    }

    SBaseNet ReplaceSession(SBaseNet session, bool disConnect)
    {
        var old = Session;
        long id = ++generation;
        if (old != null)
        {
            old.onMessage -= received;
            old.onError -= failed;
            old.onDisconnect -= disconnected;
        }
        Session = session;
        if (session != null)
        {
            received = message => Post(id, () => Receive(message));
            failed = code => Post(id, () => Game.Event.RunEvent(new EC_NetworkError { code = (int)code }));
            disconnected = () => Post(id, () =>
            {
                awaitingReconnect = true;
                SetSession(null, false);
                Game.Event.RunEvent(new EC_NetworkDisconnected());
            });
            session.onMessage += received;
            session.onError += failed;
            session.onDisconnect += disconnected;
        }
        else
        {
            received = null;
            failed = null;
            disconnected = null;
        }

        CancelPending();
        if (disConnect) old?.DisConnect();
        if (awaitingReconnect && !disposed && generation == id && session?.states == NetStates.Connect)
        {
            awaitingReconnect = false;
            Game.Event.RunEvent(new EC_NetworkReconnected());
        }
        return session;
    }

    void Post(long id, Action action) => context.Post(_ =>
    {
        if (!disposed && id == generation) action();
    }, null);

    void CancelPending()
    {
        var pending = requests.Values.Concat(calls.Values).ToArray();
        requests.Clear();
        calls.Clear();
        foreach (var item in pending) item.Task.TryCancel();
    }

    void Receive(Message message)
    {
        Pending pending;
        if (message.rpc == 0) requests.Remove(message.GetType(), out pending);
        else calls.Remove(message.rpc, out pending);

        if (pending != null && pending.Response != message.GetType())
        {
            pending.Task.SetException(new InvalidDataException($"RPC {message.rpc} expected {pending.Response}, got {message.GetType()}."));
            return;
        }

        Game.Data.Add(message);
        Game.Event.RunEvent(new EC_MessageReceived { message = message });
        if (string.IsNullOrEmpty(message.error))
            Game.Event.RunEvent((object)message, actorId: message.actorId);

        if (pending == null) return;
        if (!pending.IgnoreError && !string.IsNullOrEmpty(message.error))
            pending.Task.SetException(new InvalidOperationException(message.error));
        else pending.Task.TrySetResult(message);
    }

    public void Send(Message message)
    {
        if (Session == null) throw new InvalidOperationException("No active socket session.");
        Session.Send(message);
        Game.Event.RunEvent(new EC_MessageQueued { message = message });
    }

    public void SendRpc(Message message)
    {
        if (message.rpc == 0) message.rpc = ++rpc;
        Send(message);
    }

    public STask<Message> SendAsync(Message message, bool ignoreError = true)
    {
        var response = ResponseType(message);
        if (requests.TryGetValue(response, out var previous) && !previous.Task.IsCompleted)
            throw new InvalidOperationException($"Already waiting for {response}. Use SendRpcAsync for concurrent requests.");
        message.rpc = 0;
        return Track(requests, response, response, message, ignoreError);
    }

    public STask<Message> SendRpcAsync(Message message)
    {
        var response = ResponseType(message);
        message.rpc = ++rpc;
        return Track(calls, message.rpc, response, message, true);
    }

    static Type ResponseType(Message request) => MessageParser.GetResponseType(request.GetType())
        ?? throw new InvalidOperationException($"No response registered for {request.GetType()}.");

    public STask<Message> Wait<T>() where T : Message => Wait(typeof(T));

    public STask<Message> Wait(Type type)
    {
        if (!typeof(Message).IsAssignableFrom(type)) throw new ArgumentException("Expected a Message type.", nameof(type));
        if (requests.TryGetValue(type, out var previous) && !previous.Task.IsCompleted) return previous.Task;
        return Track(requests, type, type, null, true);
    }

    STask<Message> Track<TKey>(Dictionary<TKey, Pending> table, TKey key, Type response, Message request, bool ignoreError)
    {
        if (Session == null) throw new InvalidOperationException("No active socket session.");
        var pending = new Pending { Response = response, IgnoreError = ignoreError };
        table[key] = pending;
        void Remove()
        {
            if (table.TryGetValue(key, out var current) && current == pending) table.Remove(key);
        }
        try
        {
            var timer = new CancellationTokenSource();
            ((System.Runtime.CompilerServices.INotifyCompletion)pending.Task).OnCompleted(() =>
            {
                timer.Cancel();
                timer.Dispose();
                Remove();
            });
            _ = TimeoutAsync(pending, RequestTimeout, timer.Token);
            if (request != null) Send(request);
        }
        catch
        {
            pending.Task.TryCancel();
            throw;
        }
        return pending.Task;
    }

    async Task TimeoutAsync(Pending pending, TimeSpan timeout, CancellationToken token)
    {
        try { await Task.Delay(timeout, token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        context.Post(_ => pending.Task.SetException(new TimeoutException($"Timed out waiting for {pending.Response}.")), null);
    }

    public void DisconnectOnNext()
    {
        var old = Session;
        if (old == null) return;
        SetSession(null, false);
        context.Post(_ => { if (!ReferenceEquals(Session, old)) old.DisConnect(); }, null);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ReplaceSession(null, true);
    }
}
