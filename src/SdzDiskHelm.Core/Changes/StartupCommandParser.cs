namespace SdzDiskHelm.Core.Changes;

public static class StartupCommandParser
{
    public static string? ExtractExecutable(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        var expanded = Environment.ExpandEnvironmentVariables(command.Trim());
        string candidate;
        if (expanded.StartsWith('"'))
        {
            var end = expanded.IndexOf('"', 1);
            if (end <= 1)
            {
                return null;
            }

            candidate = expanded[1..end];
        }
        else
        {
            var exeIndex = expanded.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            candidate = exeIndex >= 0
                ? expanded[..(exeIndex + 4)]
                : expanded.Split(' ', 2)[0];
        }

        candidate = candidate.Trim().Trim('"');
        return candidate.Contains('\\') || candidate.Contains('/') ? candidate : null;
    }
}
