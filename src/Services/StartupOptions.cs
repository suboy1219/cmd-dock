namespace CmdDock.Services;

public static class StartupOptions
{
    public const string DirectoryOption = "--directory";

    public static string? ParseDirectory(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var argument = args[i];
            string? candidate = null;

            if (argument.Equals(DirectoryOption, StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Count)
                {
                    return null;
                }

                candidate = args[++i];
            }
            else if (argument.StartsWith(DirectoryOption + "=", StringComparison.OrdinalIgnoreCase))
            {
                candidate = argument[(DirectoryOption.Length + 1)..];
            }

            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return NormalizeDirectory(candidate);
            }
        }

        return null;
    }

    private static string? NormalizeDirectory(string value)
    {
        try
        {
            var path = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            var fullPath = Path.GetFullPath(path);
            return Directory.Exists(fullPath) ? fullPath : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
