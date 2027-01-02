using System.Globalization;
using NetWatchr.Core.Games;
using NetWatchr.Core.Sessions;
using NetWatchr.Core.Telemetry;

namespace NetWatchr.Core.Driving;

/// <summary>The pictures a game saves, and the sheet made of them.</summary>
public interface IDrivePictures
{
    /// <summary>The pictures in this folder and those below it that are written to their end.</summary>
    IReadOnlyList<string> Finished(string folder);

    void WriteSheet(IReadOnlyList<DrivePicture> pictures, string path);
}

/// <summary>How a run went.</summary>
/// <param name="Problem">Why it didn't get through its steps or end well, or null.</param>
/// <param name="Sheet">All pictures on one, or null when there are none.</param>
/// <param name="Errors">What the game's logs call errors; they don't fail a run.</param>
public sealed record DriveResult(string? Problem, IReadOnlyList<DrivePicture> Pictures, string? Sheet, IReadOnlyList<string> Errors);

/// <summary>
/// Plays a game by a list of steps where nobody sees or hears it: starts it, asks the kit in it, or its F1 table, for each step, and
/// asks it to quit, whatever happened. It stops at the first step that fails, and still makes the sheet.
/// </summary>
public sealed class DriveSession(IProcessHost host, SessionMonitor monitor, Launcher launcher, IDrivePictures pictures, IPlayRecords records, TimeProvider time)
{
    public static readonly TimeSpan StartWait = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan PictureWait = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan ServerQuitWait = TimeSpan.FromSeconds(60);

    /// <summary>After a click, key or command: a game acts on it a few frames after it has answered.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(300);

    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(50);

    private readonly List<DrivePicture> _taken = [];
    private readonly Dictionary<int, long> _eventsBefore = [];
    private readonly HashSet<string> _errorsTold = new(StringComparer.Ordinal);
    private DateTimeOffset _began;
    private DriveOrder? _quit;

    /// <summary>Its last step was to quit it, by its own button, say.</summary>
    private bool _quitByStep;

    /// <param name="runFolder">The run's own folder (<see cref="DriveRules.RunFolder"/>), which the monitor reads the sessions of.</param>
    public async Task<DriveResult> RunAsync(GameProject game, DrivePlan plan, string runFolder, IProgress<string>? said, CancellationToken cancellationToken)
    {
        host.EnsureFolder(DriveRules.SessionsFolder(runFolder));
        ProcessSpec spec = game.Engine == GameEngine.Unreal ? UnrealRules.Driven(game, plan, runFolder) : UnityRules.Driven(game, plan, runFolder);
        using IGameProcess process = host.Start(spec);
        launcher.Track(process);
        said?.Report("Started " + game.Product + " where nobody sees it (process " + Text(process.Id) + ").");
        ProcessState? player = null;
        string? problem = await TryAsync(async () =>
        {
            player = await ReadyAsync(process, cancellationToken).ConfigureAwait(true);
            CheckSaves(player, runFolder);
            _began = time.GetUtcNow();
            return await StepsAsync(plan, plan.Steps, plan.Most, runFolder, process, player, said, cancellationToken).ConfigureAwait(true);
        }).ConfigureAwait(true);
        if (problem is null && !_quitByStep && plan.Orders is { } orders)
            problem = await TryAsync(() => StayAsync(plan, orders, game, runFolder, process, player!, said, cancellationToken)).ConfigureAwait(true);
        string? left = await StopAsync(process, said).ConfigureAwait(true);
        // Whoever asked it to quit may build it next, so they hear of it once its files are free.
        _quit?.Done(new DriveResult(left, [], null, []));
        string? sheet = null;
        if (_taken.Count > 0)
        {
            sheet = Path.Combine(runFolder, DriveRules.SheetName);
            pictures.WriteSheet(_taken, sheet);
        }
        return new DriveResult(problem ?? left, _taken, sheet, Errors(game, runFolder));
    }

    /// <summary>Keeps the game up and does what is asked of it, until it should quit. A step that fails ends its own order only.</summary>
    private async Task<string?> StayAsync(DrivePlan plan, IDriveOrders orders, GameProject game, string runFolder, IGameProcess process, ProcessState player,
        IProgress<string>? said, CancellationToken cancellationToken)
    {
        said?.Report("It stays up until it is asked to quit, or for " + Text((int)plan.Idle.TotalMinutes) + " minutes after the last thing asked of it.");
        _errorsTold.UnionWith(Errors(game, runFolder));
        DateTimeOffset until = time.GetUtcNow() + plan.Idle;
        for (int count = 1; time.GetUtcNow() < until;)
        {
            if (_quitByStep)
                return null;
            if (process.HasExited)
                throw ClosedByItself(process);
            if (orders.Next() is not { } order)
            {
                await Task.Delay(Look, time, cancellationToken).ConfigureAwait(true);
                continue;
            }
            if (order.IsQuit)
            {
                _quit = order;
                return null;
            }
            int before = _taken.Count;
            using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(order.Left, cancellationToken);
            string? problem = await TryAsync(() => StepsAsync(plan, order.Steps, order.Most, runFolder, process, player, order.Said, either.Token)).ConfigureAwait(true);
            List<DrivePicture> taken = _taken[before..];
            string? sheet = null;
            if (taken.Count > 0)
            {
                sheet = Path.Combine(runFolder, DriveRules.SheetOf(count));
                pictures.WriteSheet(taken, sheet);
            }
            List<string> errors = Errors(game, runFolder).Where(_errorsTold.Add).ToList();
            order.Done(new DriveResult(problem, taken, sheet, errors));
            count++;
            cancellationToken.ThrowIfCancellationRequested();
            if (plan.Trouble?.Invoke() is { } trouble)
                return trouble;
            until = time.GetUtcNow() + plan.Idle;
        }
        said?.Report("Nobody asked anything of it for " + Text((int)plan.Idle.TotalMinutes) + " minutes.");
        return null;
    }

    /// <summary>What went wrong in it, or null.</summary>
    private static async Task<string?> TryAsync(Func<Task<string?>> work)
    {
        try
        {
            return await work().ConfigureAwait(true);
        }
        catch (DriveFailedException failed)
        {
            return failed.Message;
        }
        catch (OperationCanceledException)
        {
            return "It was stopped before its last step.";
        }
    }

    private async Task<ProcessState> ReadyAsync(IGameProcess process, CancellationToken cancellationToken)
    {
        ProcessState? player = null;
        await UntilAsync(() => (player = monitor.Find(process.Id))?.Hello is not null, StartWait, process, "the game never said hello", cancellationToken).ConfigureAwait(true);
        return player!;
    }

    /// <summary>Says what the game can't do before the first step instead of halfway. A server isn't there yet: its steps are checked as they come.</summary>
    private static void CheckSteps(IReadOnlyList<DriveStep> steps, ProcessState player)
    {
        foreach (CommandStep step in steps.OfType<CommandStep>().Where(each => !each.OnServer))
            CheckStep(step, player);
        foreach (HandsStep step in steps.OfType<HandsStep>())
            CheckHands(step, player);
        if (steps.OfType<PictureStep>().FirstOrDefault() is { } picture)
            CheckHands(AsHands(picture), player);
    }

    /// <summary>The kit says where the game really saves: anywhere but in this run's folder is somebody's own.</summary>
    private static void CheckSaves(ProcessState player, string runFolder)
    {
        if (player.Hello!.Kit is not { } kit)
            throw new DriveFailedException("The game has the kit but doesn't start it (GameKit.Start), so nothing in it can be asked for.");
        if (!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(kit.SavesTo)),
            Path.GetFullPath(DriveRules.SavesFolder(runFolder)), StringComparison.OrdinalIgnoreCase))
            throw new DriveFailedException("The game saves in " + kit.SavesTo + " although it was started with -saveFolder " + DriveRules.SavesFolder(runFolder)
                + ". Nothing was done in it.");
    }

    private static HandsStep AsHands(PictureStep step) => new(step.Text, "shot", new Dictionary<string, string>());

    private static void CheckHands(HandsStep step, ProcessState player)
    {
        KitInfo kit = player.Hello!.Kit!;
        if (!kit.Can.Contains(step.Name))
            throw new DriveFailedException("\"" + step.Text + "\": the kit in this game (" + kit.Version + ") can't do that. Put in a newer one with netwatchr-cli kit install.");
    }

    /// <summary>The numbers the command takes for what the step says.</summary>
    private static IReadOnlyDictionary<string, int> CheckStep(CommandStep step, ProcessState target)
    {
        CommandInfo command = target.Hello!.Commands.FirstOrDefault(each => each.Name == step.Name)
            ?? throw new DriveFailedException("\"" + step.Text + "\": " + target.Name + " has no command " + step.Name + " in its F1 table.");
        return command.Read(step.Values, out IReadOnlyDictionary<string, int> values) is { } wrong
            ? throw new DriveFailedException("\"" + step.Text + "\": " + wrong + ".") : values;
    }

    /// <summary>Does the steps in order; returns why it ran out of time, or null.</summary>
    private async Task<string?> StepsAsync(DrivePlan plan, IReadOnlyList<DriveStep> steps, TimeSpan most, string runFolder, IGameProcess process, ProcessState player,
        IProgress<string>? said, CancellationToken cancellationToken)
    {
        if (plan.ReleaseFolder is not null && ReleasePlay.Problem(steps) is { } notThere)
            return notThere;
        CheckSteps(steps, player);
        using CancellationTokenSource limit = new(most, time);
        using CancellationTokenSource both = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        for (int at = 0; at < steps.Count; at++)
        {
            DriveStep step = steps[at];
            if (plan.Trouble?.Invoke() is { } trouble)
                return trouble;
            try
            {
                string answer = await DoAsync(step, runFolder, process, player, both.Token).ConfigureAwait(true);
                said?.Report(Seconds(time.GetUtcNow() - _began) + "  " + step.Text + (answer.Length > 0 ? ": " + answer : ""));
            }
            catch (DriveFailedException) when (at == steps.Count - 1 && step is HandsStep { Name: not ("see" or "gone") } or CommandStep { OnServer: false } && process is { HasExited: true, ExitCode: 0 })
            {
                _quitByStep = true;
                said?.Report(Seconds(time.GetUtcNow() - _began) + "  " + step.Text + ": the game quit");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return "Out of time after " + Seconds(most) + ", at step " + Text(at + 1) + " of " + Text(steps.Count) + ": " + step.Text;
            }
        }
        return plan.Trouble?.Invoke();
    }

    private async Task<string> DoAsync(DriveStep step, string runFolder, IGameProcess process, ProcessState player, CancellationToken cancellationToken)
    {
        if (step is WaitStep wait)
        {
            DateTimeOffset until = time.GetUtcNow() + wait.For;
            await UntilAsync(() => time.GetUtcNow() >= until, wait.For + StartWait, process, "", cancellationToken).ConfigureAwait(true);
            return "";
        }
        ProcessState target = step.OnServer ? await ServerAsync(step, process, cancellationToken).ConfigureAwait(true) : player;
        switch (step)
        {
            case EventStep wanted:
                GameEvent? seen = null;
                await UntilAsync(() => (seen = Seen(target, wanted)) is not null, wanted.Most, process,
                    () => "\"" + step.Text + "\": it didn't happen in " + Seconds(wanted.Most) + Before(target, wanted), cancellationToken).ConfigureAwait(true);
                return string.Join(' ', seen!.Fields.Select(field => field.Key + "=" + field.Value));
            case PictureStep picture:
                return await PictureAsync(picture, runFolder, process, player, cancellationToken).ConfigureAwait(true);
            case CommandStep command:
                IReadOnlyDictionary<string, int> values = CheckStep(command, target);
                return await ActAsync(step, target, () => monitor.SendCommand(target.ProcessId, command.Name, values), process, cancellationToken).ConfigureAwait(true);
            case HandsStep { Name: "see" or "gone" } look:
                return await AskAsync(step, target, () => monitor.SendHands(target.ProcessId, look.Name, look.Values), process, cancellationToken).ConfigureAwait(true);
            case HandsStep hands:
                return await ActAsync(step, target, () => monitor.SendHands(target.ProcessId, hands.Name, hands.Values), process, cancellationToken).ConfigureAwait(true);
            default:
                throw new InvalidOperationException("Unknown step: " + step.Text);
        }
    }

    /// <summary>Does something to the game: only what it logs from here on answers a later wait.</summary>
    private async Task<string> ActAsync(DriveStep step, ProcessState target, Func<string?> send, IGameProcess process, CancellationToken cancellationToken)
    {
        foreach (ProcessState each in Ours())
            _eventsBefore[each.ProcessId] = each.EventCount;
        string answer = await AskAsync(step, target, send, process, cancellationToken).ConfigureAwait(true);
        await Task.Delay(Settle, time, cancellationToken).ConfigureAwait(true);
        return answer;
    }

    private async Task<ProcessState> ServerAsync(DriveStep step, IGameProcess process, CancellationToken cancellationToken)
    {
        ProcessState? server = null;
        await UntilAsync(() => (server = Ours().LastOrDefault(each => each.Registration.Role == "server"))?.Hello is not null, AnswerWait, process,
            "\"" + step.Text + "\": the game has no server running", cancellationToken).ConfigureAwait(true);
        return server!;
    }

    /// <summary>The latest event like this since the last click, key or command.</summary>
    private GameEvent? Seen(ProcessState target, EventStep wanted)
    {
        long fresh = target.EventCount - _eventsBefore.GetValueOrDefault(target.ProcessId);
        return target.Events.TakeLast((int)Math.Min(fresh, target.Events.Count)).LastOrDefault(each => IsLike(each, wanted));
    }

    /// <summary>Says so when the event came too early to count: then the wait belongs before the last click, key or command.</summary>
    private static string Before(ProcessState target, EventStep wanted) =>
        target.Events.Any(each => IsLike(each, wanted)) ? ", only before the last click, key or command" : "";

    private static bool IsLike(GameEvent each, EventStep wanted) =>
        each.Name == wanted.Name && wanted.Fields.All(field => each.Field(field.Key) == field.Value);

    private async Task<string> PictureAsync(PictureStep step, string runFolder, IGameProcess process, ProcessState player, CancellationToken cancellationToken)
    {
        string folder = DriveRules.PicturesFolder(runFolder);
        HashSet<string> before = pictures.Finished(folder).ToHashSet(StringComparer.Ordinal);
        await AskAsync(step, player, () => monitor.SendHands(player.ProcessId, "shot", new Dictionary<string, string>()), process, cancellationToken).ConfigureAwait(true);
        string at = Seconds(time.GetUtcNow() - _began);
        string? file = null;
        await UntilAsync(() => (file = pictures.Finished(folder).FirstOrDefault(each => !before.Contains(each))) is not null, PictureWait, process,
            "\"" + step.Text + "\": the picture never came", cancellationToken).ConfigureAwait(true);
        string label = Text(_taken.Count + 1) + (step.Label.Length > 0 ? "  " + step.Label : "") + "  (" + at + ")";
        _taken.Add(new DrivePicture(file!, label));
        return file!;
    }

    /// <summary>Asks the game for something and returns its answer. The kit waits by itself for what isn't there yet.</summary>
    private async Task<string> AskAsync(DriveStep step, ProcessState target, Func<string?> send, IGameProcess process, CancellationToken cancellationToken)
    {
        // The kit answers when a step is done, and some take as long as they say.
        TimeSpan most = AnswerWait + (step is HandsStep hands && hands.Values.TryGetValue("ms", out string? ms)
            ? TimeSpan.FromMilliseconds(int.Parse(ms, CultureInfo.InvariantCulture)) : TimeSpan.Zero);
        string id = send() ?? throw new DriveFailedException("\"" + step.Text + "\": " + target.Name + " isn't connected.");
        CommandResult? result = null;
        await UntilAsync(() => (result = target.Results.FirstOrDefault(each => each.RequestId == id)) is not null, most, process,
            "\"" + step.Text + "\": no answer in " + Seconds(most), cancellationToken).ConfigureAwait(true);
        return result!.Ran ? result.Message : throw new DriveFailedException("\"" + step.Text + "\": " + result.Message + ".");
    }

    /// <summary>Asks the game to quit, then waits for whatever it started itself (a hidden server saves and goes by itself). Returns what went wrong.</summary>
    private async Task<string?> StopAsync(IGameProcess process, IProgress<string>? said)
    {
        StopOutcome outcome = await launcher.StopAsync(process.Id, CancellationToken.None).ConfigureAwait(true);
        said?.Report("The game " + (outcome == StopOutcome.Killed ? "had to be closed by force." : "has quit."));
        if (!await GoneAsync(process.Id).ConfigureAwait(true))
        {
            foreach (ProcessState left in Running(process.Id))
                await launcher.StopAsync(left.ProcessId, CancellationToken.None).ConfigureAwait(true);
            if (!await GoneAsync(process.Id).ConfigureAwait(true))
                return "Still running: " + string.Join(", ", Running(process.Id).Select(each => each.Name + " (process " + Text(each.ProcessId) + ")")) + ".";
        }
        return outcome == StopOutcome.Killed ? "The game didn't quit when asked." : null;
    }

    private async Task<bool> GoneAsync(int player)
    {
        DateTimeOffset until = time.GetUtcNow() + ServerQuitWait;
        while (Running(player).Count > 0 && time.GetUtcNow() < until)
            await Task.Delay(Look, time, CancellationToken.None).ConfigureAwait(true);
        return Running(player).Count == 0;
    }

    private List<ProcessState> Running(int player) => Ours().Where(each => each.ProcessId != player).ToList();

    /// <summary>Every process of this run that is still there.</summary>
    private IEnumerable<ProcessState> Ours() => monitor.Sessions.SelectMany(each => each.Processes).Where(each => each.Status is not (ProcessStatus.Ended or ProcessStatus.Lost));

    private List<string> Errors(GameProject game, string runFolder) =>
        new[] { DriveRules.Player + ".log", "server.log" }.SelectMany(name => records.Follow(Path.Combine(runFolder, name)).ReadRest())
            .Select(line => PlayRules.Shown(game, line)).OfType<PlayLine>().Where(line => line.Problem).Select(line => line.Text).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Waits until something is so, and fails when it takes too long or the game closes first.</summary>
    private Task UntilAsync(Func<bool> isSo, TimeSpan most, IGameProcess process, string otherwise, CancellationToken cancellationToken) =>
        UntilAsync(isSo, most, process, () => otherwise, cancellationToken);

    private async Task UntilAsync(Func<bool> isSo, TimeSpan most, IGameProcess process, Func<string> otherwise, CancellationToken cancellationToken)
    {
        DateTimeOffset until = time.GetUtcNow() + most;
        while (!isSo())
        {
            if (process.HasExited)
                throw ClosedByItself(process);
            if (time.GetUtcNow() >= until)
                throw new DriveFailedException(otherwise() + ".");
            await Task.Delay(Look, time, cancellationToken).ConfigureAwait(true);
        }
    }

    private static DriveFailedException ClosedByItself(IGameProcess process) =>
        new("The game closed by itself (exit " + (process.ExitCode is { } code ? Text(code) : "?") + ").");

    private static string Seconds(TimeSpan span) => span.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    private sealed class DriveFailedException(string message) : Exception(message);
}
