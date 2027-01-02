using System.Text;

namespace NetWatchr.Core.Games;

/// <summary>
/// On a build server, a Library folder for each of Unity's build targets, so that going from Windows to Linux and back doesn't import and compile the
/// project again each time. The one in use is <c>Library</c>; the other waits beside it as <c>Library-Linux64</c>.
/// </summary>
/// <remarks>
/// A swap is two renames, and each folder holds a file that names its target, so a run stopped between them is put right by the next. When a folder
/// can't be moved, the build goes on with the one that is there: slower, never wrong.
/// </remarks>
public static class UnityLibrary
{
    public const string Windows = "Win64";
    private const string Linux = "Linux64";
    private const string MarkName = "netwatchr-target.txt";

    public static void Switch(IBuildWorkspace workspace, string project, string target, IProgress<string>? progress)
    {
        string library = Path.Combine(project, "Library");
        string wanted = Aside(target);
        string mark = Path.Combine(library, MarkName);
        if (workspace.FolderExists(library))
        {
            // Without a mark it is from before this: Windows, unless that one is already waiting.
            string current = workspace.ReadText(mark)?.Trim() is { Length: > 0 } named ? named : workspace.FolderExists(Aside(Windows)) ? Linux : Windows;
            if (current == target)
            {
                Mark();
                return;
            }
            if (workspace.FolderExists(Aside(current)) || !workspace.MoveFolder(library, Aside(current)))
            {
                progress?.Report("Building " + target + " with the " + current + " Library: it couldn't be put aside.");
                return;
            }
            // Git leaves the folder out by itself, whatever the game's own list says.
            workspace.WriteBytes(Path.Combine(Aside(current), ".gitignore"), Encoding.UTF8.GetBytes("*\n"));
            if (!workspace.FolderExists(wanted))
            {
                progress?.Report("First " + target + " build here: starting its Library from a copy of " + current + "'s.");
                workspace.MirrorFolder(Aside(current), library, []);
            }
        }
        if (workspace.FolderExists(wanted) && !workspace.MoveFolder(wanted, library))
            progress?.Report("The " + target + " Library couldn't be put back, so Unity starts a new one.");
        Mark();

        string Aside(string of) => Path.Combine(project, "Library-" + of);

        void Mark() => workspace.WriteBytes(mark, Encoding.UTF8.GetBytes(target));
    }
}
