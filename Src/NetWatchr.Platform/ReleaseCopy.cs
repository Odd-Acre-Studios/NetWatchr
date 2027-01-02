using NetWatchr.Core.Driving;
using NetWatchr.Core.Games;

namespace NetWatchr.Platform;

/// <summary>Makes the copy of a release that is played, with the kit beside it (<see cref="ReleasePlay"/>). The release itself isn't touched.</summary>
public static class ReleaseCopy
{
    /// <summary>The copy's folder, inside the run's, or why there can't be one.</summary>
    public static (string? Folder, string? Problem) Make(GameProject game, string runFolder)
    {
        if (!Directory.Exists(ReleasePlay.AssembliesFolder(game.BuildFolder, game)))
            return (null, "This release was made with IL2CPP, which has no place for the kit. Play the one that build --release makes.");
        if (File.Exists(Path.Combine(ReleasePlay.AssembliesFolder(game.BuildFolder, game), game.TelemetryAssembly + ".dll")))
            return (null, "The last build is a development build. Make a release with build --release, or leave --release out.");
        if (Compiler(game) is not { } compiler)
            return (null, "Unity " + game.EngineVersion + " isn't installed here, and its compiler has to make the kit for this release.");
        string folder = Path.Combine(runFolder, ReleasePlay.FolderName);
        if (FolderMirror.Make(game.BuildFolder, folder, []) is null)
            return (null, "The release couldn't be copied from " + game.BuildFolder + ": one of its files is open, or the disk is full.");
        string assemblies = ReleasePlay.AssembliesFolder(folder, game);
        string sources = Path.Combine(runFolder, "kit");
        string answers = Path.Combine(sources, "compile.rsp");
        List<string> files = KitFiles.Unity.WriteSources(sources);
        File.WriteAllText(answers, ReleasePlay.CompilerAnswers(Path.Combine(assemblies, ReleasePlay.KitFile), Directory.EnumerateFiles(assemblies, "*.dll").ToList(), files));
        (int exit, string said, string wrong) = Programs.Run(compiler.Runner, [compiler.Library, "-noconfig", "@" + answers]);
        if (exit != 0)
            return (null, "The kit doesn't fit this release: " + (said + wrong).Split('\n')[0].Trim());
        Change(Path.Combine(ReleasePlay.DataFolder(folder, game), "ScriptingAssemblies.json"), ReleasePlay.WithAssembly);
        Change(Path.Combine(ReleasePlay.DataFolder(folder, game), "RuntimeInitializeOnLoads.json"), ReleasePlay.WithStarts);
        return (folder, null);
    }

    /// <summary>Takes the copy away once it has been played: it is as large as the game.</summary>
    public static void Remove(string runFolder)
    {
        try
        {
            Directory.Delete(Path.Combine(runFolder, ReleasePlay.FolderName), recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // It goes with the run's folder later.
        }
    }

    private static void Change(string file, Func<string, string> change) => File.WriteAllText(file, change(File.ReadAllText(file)));

    /// <summary>The C# compiler that comes with the game's own Unity.</summary>
    private static (string Runner, string Library)? Compiler(GameProject game)
    {
        if (new UnityWorkspace().EditorPath(game.EngineVersion) is not { } editor)
            return null;
        string sdk = Path.Combine(Path.GetDirectoryName(editor)!, "Data", "DotNetSdk");
        string runner = Path.Combine(sdk, "dotnet.exe");
        string? library = Directory.Exists(Path.Combine(sdk, "sdk"))
            ? Directory.EnumerateDirectories(Path.Combine(sdk, "sdk")).Select(each => Path.Combine(each, "Roslyn", "bincore", "csc.dll")).FirstOrDefault(File.Exists) : null;
        return File.Exists(runner) && library is not null ? (runner, library) : null;
    }
}
