using System.Text;
using NetWatchr.Core.Projects;

namespace NetWatchr.Core.Games;

/// <summary>
/// Looks at what Unity built: the program is there, NetWatchr's telemetry and whatever else the game keeps to development builds
/// (<see cref="GameManifest.DevelopmentOnly"/>) is in those and in no release, and a game split into a server and a client part has each only where it belongs.
/// </summary>
public static class UnityBuildCheck
{
    /// <summary>In the Windows game's folder: the server it starts for playing alone, in a game with a server part.</summary>
    private const string BuiltInServer = "Server";

    private sealed record Program(string Folder, string Executable, bool IsServer, bool IsIl2Cpp);

    /// <summary>What is wrong with the build, or null.</summary>
    public static string? Problem(GameProject game, BuildKind kind, IBuildWorkspace workspace)
    {
        bool development = kind is BuildKind.Development or BuildKind.LinuxServer or BuildKind.LinuxClient;
        (IReadOnlyList<string> server, IReadOnlyList<string> client) = ArchitectureCheck.Sides(workspace.ReadText(Path.Combine(game.Folder, ArchitectureCheck.FileName)) ?? "");
        foreach (Program program in Programs(game, kind, server.Count > 0))
        {
            if (!workspace.FileExists(Path.Combine(program.Folder, program.Executable)))
                return "Unity says it built the game, but there is no " + program.Executable + " in " + program.Folder + ".";
            string data = Path.Combine(program.Folder, game.Product + "_Data");
            byte[] code = program.IsIl2Cpp ? workspace.ReadBytes(Path.Combine(data, "il2cpp_data", "Metadata", "global-metadata.dat")) ?? [] : [];
            string managed = Path.Combine(data, "Managed");

            string? telemetry = HasAssembly(game.TelemetryAssembly) ? game.TelemetryAssembly
                : program.IsIl2Cpp ? TelemetryTrace.In(code) ? "global-metadata.dat" : null
                : Path.GetFileName(TelemetryTrace.Find(workspace.Files(managed, "*.dll"), workspace.ReadBytes));
            if (telemetry is not null && !development)
                return "The release build contains NetWatchr's telemetry (" + telemetry + "); it must not.";
            if (development && game.HasKit && !HasAssembly(GameProject.KitAssembly))
                return "The development build is missing NetWatchr's kit (" + GameProject.KitAssembly + "), though the game has it.";
            if (development && telemetry is null)
                return "The development build is missing NetWatchr's telemetry. Put the kit in the game with kit install, then build again.";
            foreach (string name in game.Manifest.DevelopmentOnly)
            {
                bool has = Names(name);
                if (has && !development)
                    return "The release build contains " + name + ", which " + GameManifest.FileName + " keeps to development builds.";
                if (!has && development && !program.IsServer)
                    return "The development build has no " + name + ", which " + GameManifest.FileName + " keeps to development builds. If it has another name now, nothing would notice it in a release.";
            }
            foreach ((string part, bool isServers) in server.Select(each => (each, true)).Concat(client.Select(each => (each, false))))
            {
                if (HasAssembly(part) != (isServers == program.IsServer))
                    return program.Folder + (isServers == program.IsServer ? " is missing " : " contains ") + part + ", the game's " + (isServers ? "server" : "client") + " part.";
            }

            bool HasAssembly(string assembly) => program.IsIl2Cpp ? Contains(code, assembly) : workspace.FileExists(Path.Combine(managed, assembly + ".dll"));

            bool Names(string name) => program.IsIl2Cpp ? Contains(code, name)
                : HasAssembly(name) || workspace.Files(managed, "*.dll").Any(each => workspace.ReadBytes(each) is { } bytes && Contains(bytes, name));
        }
        return null;
    }

    private static IEnumerable<Program> Programs(GameProject game, BuildKind kind, bool split)
    {
        const string Linux = ".x86_64", Windows = ".exe";
        switch (kind)
        {
            case BuildKind.LinuxServer:
                yield return new Program(game.ServerBuildFolder, game.Product + Linux, true, false);
                break;
            case BuildKind.LinuxServerRelease:
                yield return new Program(game.ShippedServerFolder, game.Product + Linux, true, false);
                break;
            case BuildKind.LinuxClient:
                yield return new Program(game.LinuxClientBuildFolder, game.Product + Linux, false, false);
                break;
            default:
                string folder = PlayRules.BuildFolder(game, kind == BuildKind.Il2Cpp ? Backend.Il2Cpp : Backend.Mono);
                yield return new Program(folder, game.Product + Windows, false, kind == BuildKind.Il2Cpp);
                if (split)
                    yield return new Program(Path.Combine(folder, BuiltInServer), game.Product + Windows, true, false);
                break;
        }
    }

    /// <summary>Whether compiled code names something: names are kept as they are in an assembly, and in IL2CPP's own list.</summary>
    internal static bool Contains(byte[] code, string name) => code.AsSpan().IndexOf(Encoding.UTF8.GetBytes(name)) >= 0;
}
