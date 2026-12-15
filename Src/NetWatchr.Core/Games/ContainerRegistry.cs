namespace NetWatchr.Core.Games;

/// <summary>
/// The containers NetWatchr started, and the process standing for each: a networked game's server runs in a Linux
/// container (Matt, 2026-12-14), started by an attached <c>docker run</c>, which lives exactly as long as the server.
/// The server registers under the container's name (its own process id means nothing outside the container); the
/// session directory reads it as that <c>docker run</c>'s process, so watching, stopping and the rows work as for any
/// process. Shared by the launcher (which fills it) and the session directory (which reads it).
/// </summary>
public sealed class ContainerRegistry
{
    private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public void Register(string container, int processId)
    {
        lock (_gate)
            _byName[container] = processId;
    }

    public void Forget(string container)
    {
        lock (_gate)
            _byName.Remove(container);
    }

    /// <summary>The <c>docker run</c> process of a container NetWatchr started.</summary>
    public bool TryGetProcess(string container, out int processId)
    {
        lock (_gate)
            return _byName.TryGetValue(container, out processId);
    }

    /// <summary>The container a <c>docker run</c> process started, if it's one of these.</summary>
    public bool TryGetContainer(int processId, out string container)
    {
        lock (_gate)
        {
            foreach ((string name, int id) in _byName)
            {
                if (id == processId)
                {
                    container = name;
                    return true;
                }
            }
        }
        container = "";
        return false;
    }
}
