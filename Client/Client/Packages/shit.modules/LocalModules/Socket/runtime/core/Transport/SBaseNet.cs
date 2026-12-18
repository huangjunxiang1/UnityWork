using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

public enum NetStates { None, Connect }
public enum ServerType { TCP, UDP }
public enum NetError { UnKnown, ReadError, ParseError, DataError, SendError }

// A transport owns one connection. Use a new transport for a new session.
public abstract class SBaseNet : IDisposable
{
    readonly object gate = new();
    readonly Queue<byte[]> outgoing = new();
    readonly SemaphoreSlim available = new(0);
    readonly CommandFormat format;
    Task<bool> connecting;
    bool started;
    volatile bool closed;
    volatile NetStates state;

    protected SBaseNet(IPEndPoint ip, CommandFormat format, bool connected = false)
    {
        IP = ip ?? throw new ArgumentNullException(nameof(ip));
        Session = Util.RandomInt();
        this.format = format;
        if (connected) state = NetStates.Connect;
    }

    public IPEndPoint IP { get; }
    public int Session { get; }
    public NetStates states => state;
    public abstract ServerType serverType { get; }
    public event Action<NetError> onError;
    public event Action<Message> onMessage;
    public event Action onDisconnect;

    protected abstract Task OpenAsync();
    protected abstract Task<int> ReadAsync(byte[] buffer);
    protected abstract Task WriteAsync(byte[] packet);
    protected abstract void CloseTransport();

    public Task<bool> Connect()
    {
        lock (gate)
        {
            if (closed) return Task.FromResult(false);
            if (state == NetStates.Connect) return Task.FromResult(true);
            return connecting ??= ConnectOnce();
        }
    }

    async Task<bool> ConnectOnce()
    {
        try
        {
            await OpenAsync().ConfigureAwait(false);
            lock (gate)
            {
                if (closed) return false;
                state = NetStates.Connect;
                return true;
            }
        }
        catch (Exception error)
        {
            Fail(NetError.UnKnown, error);
            return false;
        }
    }

    public void Work(bool mulThread = true)
    {
        lock (gate)
        {
            EnsureConnected();
            if (started) return;
            started = true;
        }
        if (mulThread)
        {
            _ = Task.Run(ReceiveLoop);
            _ = Task.Run(SendLoop);
        }
        else
        {
            _ = ReceiveLoop();
            _ = SendLoop();
        }
    }

    void EnsureConnected()
    {
        if (closed || state != NetStates.Connect) throw new InvalidOperationException("Session is not connected.");
    }

    public void Send(Message message)
    {
        EnsureConnected();
        // Snapshot before returning so later changes to a reused request cannot change the wire RPC id.
        byte[] packet = MessageCodec.Encode(message, format, serverType == ServerType.UDP ? 65507 : MessageCodec.MaxLength);
        lock (gate)
        {
            EnsureConnected();
            if (outgoing.Count >= 1024) throw new InvalidOperationException("Socket send queue is full.");
            outgoing.Enqueue(packet);
            available.Release();
        }
    }

    async Task SendLoop()
    {
        try
        {
            while (!closed)
            {
                await available.WaitAsync().ConfigureAwait(false);
                byte[] packet;
                lock (gate)
                {
                    if (closed) return;
                    packet = outgoing.Dequeue();
                }
                await WriteAsync(packet).ConfigureAwait(false);
            }
        }
        catch (Exception error) { Fail(NetError.SendError, error); }
    }

    async Task ReceiveLoop()
    {
        var buffer = new byte[MessageCodec.MaxLength];
        try
        {
            while (!closed)
            {
                int count = await ReadAsync(buffer).ConfigureAwait(false);
                if (closed) return;
                if (count == 0 && serverType == ServerType.TCP) { DisConnect(); return; }
                Message message;
                try { message = MessageCodec.Decode(buffer, count, format); }
                catch (Exception error)
                {
                    Report(error is InvalidDataException ? NetError.DataError : NetError.ParseError, error);
                    continue;
                }
                onMessage?.Invoke(message);
            }
        }
        catch (Exception error) { Fail(error is InvalidDataException ? NetError.DataError : NetError.ReadError, error); }
    }

    void Report(NetError code, Exception error)
    {
        Loger.Error($"Socket {code}: {error}");
        onError?.Invoke(code);
    }

    void Fail(NetError code, Exception error) => Close(code, error);
    public void DisConnect() => Close(default, null);
    public void Dispose() => DisConnect();

    void Close(NetError code, Exception error)
    {
        lock (gate)
        {
            if (closed) return;
            closed = true;
            state = NetStates.None;
            outgoing.Clear();
            available.Release();
        }
        try { CloseTransport(); }
        finally
        {
            try { if (error != null) Report(code, error); }
            finally { onDisconnect?.Invoke(); }
        }
    }
}
