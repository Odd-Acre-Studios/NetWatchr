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
/// Plays a game by a list of steps where nobody sees or hears it: starts it, asks it for each step through its F1 table, and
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
    private static readonly TimeSpan AskAgain = TimeSpan.FromMilliseconds(500);

    private readonly List<DrivePicture> _taken = [];
    private readonly Dictionary<int, long> _eventsBefore = [];
    private bool _hasActed;

    /// <param name="runFolder">The run's own folder (<see cref="DriveRules.RunFolder"/>), which the monitor reads the sessions of.</param>
    public async Task<DriveResult> RunAsync(GameProject game, DrivePlan plan, string runFolder, IProgress<string>? said, CancellationToken cancellationToken)
    {
        host.EnsureFolder(DriveRules.SessionsFolder(runFolder));
        ProcessSpec spec = game.Engine == GameEngine.Unity ? UnityRules.Driven(game, plan, runFolder) : UnrealRules.Driven(game, plan, runFolder);
        using IGameProcess process = host.Start(spec);
        launcher.Track(process);
        said?.Report("Started " + game.Product + " where nobody sees it (process " + Text(process.Id) + ").");
        string? problem = null;
        try
        {
            ProcessState player = await ReadyAsync(process, cancellationToken).ConfigureAwait(true);
            CheckSaves(player, runFolder);
            CheckSteps(plan.Steps, player);
            problem = await StepsAsync(plan, runFolder, process, player, said, cancellationToken).ConfigureAwait(true);
        }
        catch (DriveFailedException failed)
        {
            problem = failed.Message;
        }
        catch (OperationCanceledException)
        {
            problem = "It was stopped before its last step.";
        }
        string? left = await StopAsync(process, said).ConfigureAwait(true);
        string? sheet = null;
        if (_taken.Count > 0)
        {
            sheet = Path.Combine(runFolder, DriveRules.SheetName);
            pictures.WriteSheet(_taken, sheet);
        }
        return new DriveResult(problem ?? left, _taken, sheet, Errors(game, runFolder));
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

    /// <summary>A game with the kit says where it really saves: anywhere but in this run's folder is somebody's own.</summary>
    private static void CheckSaves(ProcessState player, string runFolder)
    {
        if (player.Hello!.Kit is { } kit && !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(kit.SavesTo)),
            Path.GetFullPath(DriveRules.SavesFolder(runFolder)), StringComparison.OrdinalIgnoreCase))
            throw new DriveFailedException("The game saves in " + kit.SavesTo + " although it was started with -saveFolder " + DriveRules.SavesFolder(runFolder)
                + ". Nothing was done in it.");
    }

    private static HandsStep AsHands(PictureStep step) => new(step.Text, "shot", new Dictionary<string, string>());

    private static void CheckHands(HandsStep step, ProcessState player)
    {
        if (player.Hello!.Kit is { } kit)
        {
            if (!kit.Can.Contains(step.Name))
                throw new DriveFailedException("\"" + step.Text + "\": the kit in this game (" + kit.Version + ") can't do that. Put in a newer one with netwatchr-cli kit install.");
            return;
        }
        if (step.Name == "shot")
        {
            CheckStep(new CommandStep(step.Text, false, FirstUnrealHands.PictureCommand, new Dictionary<string, int>()), player);
            return;
        }
        foreach (CommandStep command in FirstUnrealHands.For(step) ?? throw new DriveFailedException("\"" + step.Text + "\": this needs NetWatchr's kit, which Unreal games don't have yet."))
            CheckStep(command, player);
    }

    private static void CheckStep(CommandStep step, ProcessState target)
    {
        CommandInfo command = target.Hello!.Commands.FirstOrDefault(each => each.Name == step.Name)
            ?? throw new DriveFailedException("\"" + step.Text + "\": " + target.Name + " has no command " + step.Name + " in its F1 table.");
        if (command.Check(step.Values) is { } wrong)
            throw new DriveFailedException("\"" + step.Text + "\": " + wrong + ".");
    }

    /// <summary>Does the steps in order; returns why it ran out of time, or null.</summary>
    private async Task<string?> StepsAsync(DrivePlan plan, string runFolder, IGameProcess process, ProcessState player, IProgress<string>? said, CancellationToken cancellationToken)
    {
        DateTimeOffset began = time.GetUtcNow();
        using CancellationTokenSource limit = new(plan.Most, time);
        using CancellationTokenSource both = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        for (int at = 0; at < plan.Steps.Count; at++)
        {
            DriveStep step = plan.Steps[at];
            try
            {
                string answer = await DoAsync(step, runFolder, process, player, began, both.Token).ConfigureAwait(true);
                said?.Report(Seconds(time.GetUtcNow() - began) + "  " + step.Text + (answer.Length > 0 ? ": " + answer : ""));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return "Out of time after " + Seconds(plan.Most) + ", at step " + Text(at + 1) + " of " + Text(plan.Steps.Count) + ": " + step.Text;
            }
        }
        return null;
    }

    private async Task<string> DoAsync(DriveStep step, string runFolder, IGameProcess process, ProcessState player, DateTimeOffset began, CancellationToken cancellationToken)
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
                return await PictureAsync(picture, runFolder, process, player, began, cancellationToken).ConfigureAwait(true);
            case CommandStep command:
                CheckStep(command, target);
                return await ActAsync(step, target, [() => monitor.SendCommand(target.ProcessId, command.Name, command.Values)], process, cancellationToken).ConfigureAwait(true);
            case HandsStep { Name: "see" or "gone" } look:
                return await AskAsync(step, target, () => monitor.SendHands(target.ProcessId, look.Name, look.Values), process, cancellationToken).ConfigureAwait(true);
            case HandsStep hands:
                return await ActAsync(step, target, target.Hello!.Kit is not null
                    ? [() => monitor.SendHands(target.ProcessId, hands.Name, hands.Values)]
                    : FirstUnrealHands.For(hands)!.Select(each => (Func<string?>)(() => monitor.SendCommand(target.ProcessId, each.Name, each.Values))).ToList(),
                    process, cancellationToken).ConfigureAwait(true);
            default:
                throw new InvalidOperationException("Unknown step: " + step.Text);
        }
    }

    /// <summary>Does something to the game: only what it logs from here on answers a later wait.</summary>
    private async Task<string> ActAsync(DriveStep step, ProcessState target, IReadOnlyList<Func<string?>> sends, IGameProcess process, CancellationToken cancellationToken)
    {
        foreach (ProcessState each in Ours())
            _eventsBefore[each.ProcessId] = each.EventCount;
        string answer = "";
        foreach (Func<string?> send in sends)
            answer = await AskAsync(step, target, send, process, cancellationToken).ConfigureAwait(true);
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

    private async Task<string> PictureAsync(PictureStep step, string runFolder, IGameProcess process, ProcessState player, DateTimeOffset began, CancellationToken cancellationToken)
    {
        string folder = DriveRules.PicturesFolder(runFolder);
        HashSet<string> before = pictures.Finished(folder).ToHashSet(StringComparer.Ordinal);
        await AskAsync(step, player, () => player.Hello!.Kit is null ? monitor.SendCommand(player.ProcessId, FirstUnrealHands.PictureCommand, new Dictionary<string, int>())
            : monitor.SendHands(player.ProcessId, "shot", new Dictionary<string, string>()), process, cancellationToken).ConfigureAwait(true);
        string at = Seconds(time.GetUtcNow() - began);
        string? file = null;
        await UntilAsync(() => (file = pictures.Finished(folder).FirstOrDefault(each => !before.Contains(each))) is not null, PictureWait, process,
            "\"" + step.Text + "\": the picture never came", cancellationToken).ConfigureAwait(true);
        string label = Text(_taken.Count + 1) + (step.Label.Length > 0 ? "  " + step.Label : "") + "  (" + at + ")";
        _taken.Add(new DrivePicture(file!, label));
        return file!;
    }

    /// <summary>
    /// Asks the game for something and returns its answer. Until a game without the kit has done one thing, a refusal only means
    /// it is still loading, so it is asked again; a refused command did nothing, so asking twice does no harm. The kit waits by itself.
    /// </summary>
    private async Task<string> AskAsync(DriveStep step, ProcessState target, Func<string?> send, IGameProcess process, CancellationToken cancellationToken)
    {
        DateTimeOffset loadingUntil = time.GetUtcNow() + AnswerWait;
        // The kit answers when a step is done, and some take as long as they say.
        TimeSpan most = AnswerWait + (step is HandsStep hands && hands.Values.TryGetValue("ms", out string? ms)
            ? TimeSpan.FromMilliseconds(int.Parse(ms, CultureInfo.InvariantCulture)) : TimeSpan.Zero);
        while (true)
        {
            string id = send() ?? throw new DriveFailedException("\"" + step.Text + "\": " + target.Name + " isn't connected.");
            CommandResult? result = null;
            await UntilAsync(() => (result = target.Results.FirstOrDefault(each => each.RequestId == id)) is not null, most, process,
                "\"" + step.Text + "\": no answer in " + Seconds(most), cancellationToken).ConfigureAwait(true);
            if (result!.Ran)
            {
                _hasActed = true;
                return result.Message;
            }
            if (_hasActed || target.Hello!.Kit is not null || time.GetUtcNow() >= loadingUntil)
                throw new DriveFailedException("\"" + step.Text + "\": " + (target.Hello!.Kit is null ? "refused, " : "") + result.Message + ".");
            await Task.Delay(AskAgain, time, cancellationToken).ConfigureAwait(true);
        }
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
                throw new DriveFailedException("The game closed by itself (exit " + (process.ExitCode is { } code ? Text(code) : "?") + ").");
            if (time.GetUtcNow() >= until)
                throw new DriveFailedException(otherwise() + ".");
            await Task.Delay(Look, time, cancellationToken).ConfigureAwait(true);
        }
    }

    private static string Seconds(TimeSpan span) => span.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    private sealed class DriveFailedException(string message) : Exception(message);
}
