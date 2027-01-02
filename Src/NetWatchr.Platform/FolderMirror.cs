namespace NetWatchr.Platform;

/// <summary>Makes one folder the same as another: what is missing or different is copied, and what isn't there is removed.</summary>
public static class FolderMirror
{
    /// <summary>How many bytes the folder holds then, or null when one of its files is open.</summary>
    /// <param name="leave">Names of folders that are neither copied nor removed, at any depth.</param>
    public static long? Make(string from, string to, IReadOnlyList<string> leave)
    {
        try
        {
            long size = 0;
            List<(FileInfo From, string To)> copies = [];
            Plan(new DirectoryInfo(from), new DirectoryInfo(to));
            Parallel.ForEach(copies, new ParallelOptions { MaxDegreeOfParallelism = 8 }, each => each.From.CopyTo(each.To, overwrite: true));
            return size;

            void Plan(DirectoryInfo source, DirectoryInfo target)
            {
                target.Create();
                Dictionary<string, FileInfo> there = target.EnumerateFiles().ToDictionary(each => each.Name, StringComparer.OrdinalIgnoreCase);
                foreach (FileInfo file in source.EnumerateFiles())
                {
                    size += file.Length;
                    if (!there.Remove(file.Name, out FileInfo? old) || old.Length != file.Length || old.LastWriteTimeUtc != file.LastWriteTimeUtc)
                        copies.Add((file, Path.Combine(target.FullName, file.Name)));
                }
                foreach (FileInfo gone in there.Values)
                    gone.Delete();
                Dictionary<string, DirectoryInfo> folders = target.EnumerateDirectories().Where(each => !Left(each)).ToDictionary(each => each.Name, StringComparer.OrdinalIgnoreCase);
                foreach (DirectoryInfo folder in source.EnumerateDirectories().Where(each => !Left(each)))
                {
                    folders.Remove(folder.Name);
                    Plan(folder, new DirectoryInfo(Path.Combine(target.FullName, folder.Name)));
                }
                foreach (DirectoryInfo gone in folders.Values)
                    Remove(gone);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException || exception is AggregateException { InnerException: IOException or UnauthorizedAccessException })
        {
            return null;
        }

        bool Left(DirectoryInfo folder) => leave.Contains(folder.Name, StringComparer.OrdinalIgnoreCase);

        // A folder that isn't in the source may still hold one that stays.
        void Remove(DirectoryInfo folder)
        {
            foreach (FileInfo file in folder.EnumerateFiles())
                file.Delete();
            foreach (DirectoryInfo each in folder.EnumerateDirectories().Where(each => !Left(each)))
                Remove(each);
            if (!folder.EnumerateFileSystemInfos().Any())
                folder.Delete();
        }
    }
}
