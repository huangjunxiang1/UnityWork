using System.Collections.Concurrent;

sealed class MachineHeartbeat(Workspace store, RpcDispatcher rpc, ILogger<MachineHeartbeat> logger) : BackgroundService
{
    sealed record Target(Guid Group, Guid Task, Uri Endpoint);
    volatile Target[] targets = [];
    readonly ConcurrentDictionary<Uri, bool> online = new();

    public Dictionary<string, bool> VisibleTo(AccountInfo user)
    {
        var result = new Dictionary<string, bool>();
        foreach (var target in targets)
            if (user.Sees(target.Group, target.Task) && online.TryGetValue(target.Endpoint, out var value))
                result[target.Endpoint.AbsoluteUri] = value;
        return result;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = stoppingToken };
        do
        {
            try
            {
                targets = (from g in store.Read().Config.Groups from t in g.Tasks from s in t.Servers
                           where s.Host != RpcNetwork.UnconfiguredHost
                           select new Target(g.Id, t.Id, s.Address())).ToArray();
                var endpoints = targets.Select(t => t.Endpoint).ToHashSet();
                foreach (var removed in online.Keys.Where(key => !endpoints.Contains(key))) online.TryRemove(removed, out _);
                await Parallel.ForEachAsync(endpoints, parallel, async (endpoint, token) =>
                {
                    online[endpoint] = await rpc.IsOnline(endpoint, token);
                });
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                targets = [];
                online.Clear();
                logger.LogError(e, "更新物理机连接状态失败");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
