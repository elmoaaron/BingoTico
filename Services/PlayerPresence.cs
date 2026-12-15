namespace BingoTico.Services;

public sealed class PlayerPresence
{
    private readonly object gate = new();
    private readonly Dictionary<string, (string Code, Guid PlayerId)> connections = new();

    public (string? Removed, string? Added) Register(string connectionId, string code, Guid playerId, CancellationToken disconnected)
    {
        lock (gate)
        {
            if (disconnected.IsCancellationRequested) return (null, null);
            if (connections.TryGetValue(connectionId, out var existing) && existing == (code, playerId))
                return (null, null);
            string? removed = null;
            if (connections.Remove(connectionId, out existing) && !connections.Values.Contains(existing))
                removed = existing.Code;
            var entry = (code, playerId);
            var alreadyPresent = connections.Values.Contains(entry);
            connections[connectionId] = entry;
            return (removed, alreadyPresent ? null : code);
        }
    }

    public string? Remove(string connectionId)
    {
        lock (gate)
        {
            if (!connections.Remove(connectionId, out var entry)) return null;
            return connections.Values.Contains(entry) ? null : entry.Code;
        }
    }

    public HashSet<Guid> ConnectedPlayers(string code)
    {
        lock (gate)
            return connections.Values.Where(entry => entry.Code == code).Select(entry => entry.PlayerId).ToHashSet();
    }
}
