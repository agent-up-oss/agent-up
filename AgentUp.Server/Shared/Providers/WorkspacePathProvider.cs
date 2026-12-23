namespace AgentUp.Server.Shared.Providers;

public static class WorkspacePathProvider
{
    /// <summary>As many links as Linux follows in one path.</summary>
    private const int MaximumLinks = 40;

    public static string ResolveWorkspacePath(string root, string? relativePath, string pathKind)
    {
        if (string.IsNullOrWhiteSpace(root))
            throw new InvalidOperationException("Workspace path must not be empty.");

        var rootFullPath = Path.GetFullPath(root);
        if (string.IsNullOrWhiteSpace(relativePath))
            return rootFullPath;

        if (Path.IsPathRooted(relativePath))
            throw new InvalidOperationException($"{pathKind} must be relative to the workspace root.");

        var fullPath = Path.GetFullPath(Path.Join(rootFullPath, relativePath));
        EnsureLexicallyContained(rootFullPath, fullPath, pathKind);
        EnsurePhysicallyContained(rootFullPath, fullPath, pathKind);

        return fullPath;
    }

    public static string ResolveWorkspaceRootFile(string root, string relativeFilePath, string pathKind)
    {
        if (string.IsNullOrWhiteSpace(relativeFilePath) || relativeFilePath != relativeFilePath.Trim())
            throw new InvalidOperationException($"{pathKind} paths must not be empty.");

        if (Path.IsPathRooted(relativeFilePath))
            throw new InvalidOperationException($"{pathKind} must be relative to the workspace root.");

        if (relativeFilePath.Contains("..", StringComparison.Ordinal))
            throw new InvalidOperationException($"{pathKind} must stay under the workspace root.");

        foreach (var segment in relativeFilePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment is "." or "..")
                throw new InvalidOperationException($"{pathKind} must stay under the workspace root.");

            if (segment.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '.' and not '_' and not '-'))
                throw new InvalidOperationException($"{pathKind} contains unsafe characters.");
        }

        return ResolveWorkspacePath(root, relativeFilePath, pathKind);
    }

    private static void EnsureLexicallyContained(string rootFullPath, string fullPath, string pathKind)
    {
        var relative = Path.GetRelativePath(rootFullPath, fullPath);
        if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || relative.StartsWith("..\\", StringComparison.Ordinal))
            throw new InvalidOperationException($"{pathKind} must stay under the workspace root.");
    }

    private static void EnsurePhysicallyContained(string rootFullPath, string fullPath, string pathKind)
    {
        if (!IsPhysicallyContained(rootFullPath, fullPath))
            throw new InvalidOperationException($"{pathKind} must stay under the workspace root.");
    }

    /// <summary>Whether a path is under the root once every symbolic link on the way is followed.</summary>
    public static bool IsPhysicallyContained(string root, string path) => ResolveInside(root, path) is not null;

    /// <summary>
    /// The file or folder a path really names, or null when that is outside the root. Open this
    /// path, not the one that was asked for: the text of a link can name something else.
    /// </summary>
    public static string? ResolveInside(string root, string path)
    {
        if (ResolvePhysicalPath(root) is not { } physicalRoot || ResolvePhysicalPath(path) is not { } physicalPath)
            return null;
        var relative = Path.GetRelativePath(physicalRoot, physicalPath);
        var inside = relative != ".." && !Path.IsPathRooted(relative)
            && !relative.StartsWith("../", StringComparison.Ordinal) && !relative.StartsWith("..\\", StringComparison.Ordinal);
        return inside ? physicalPath : null;
    }

    /// <summary>
    /// Follows one link at a time and resolves its target again from the start, because a target
    /// can itself lead through another link. Null when the links never end.
    /// </summary>
    private static string? ResolvePhysicalPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var root = Path.GetPathRoot(fullPath)!;
        var pending = new Stack<string>();
        Push(pending, fullPath[root.Length..]);
        var current = root;
        var links = 0;
        while (pending.TryPop(out var segment))
        {
            if (segment == ".")
                continue;
            if (segment == "..")
            {
                current = Path.GetDirectoryName(current) ?? current;
                continue;
            }

            var next = Path.Join(current, segment);
            if (new FileInfo(next).LinkTarget is not { } target)
            {
                current = next;
                continue;
            }

            if (++links > MaximumLinks)
                return null;
            var targetRoot = Path.IsPathRooted(target) ? Path.GetPathRoot(target)! : string.Empty;
            if (targetRoot.Length > 0)
                current = Path.GetFullPath(targetRoot);
            Push(pending, target[targetRoot.Length..]);
        }

        return Path.GetFullPath(current);
    }

    private static void Push(Stack<string> pending, string path)
    {
        foreach (var segment in path
                     .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
                     .Reverse())
            pending.Push(segment);
    }
}
