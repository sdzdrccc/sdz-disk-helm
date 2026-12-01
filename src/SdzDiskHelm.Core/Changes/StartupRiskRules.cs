using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Changes;

public sealed class StartupRiskInput
{
    public ChangeScope Scope { get; init; }
    public StartupSource Source { get; init; }
    public SignatureState Signature { get; init; }
    public string? ExecutablePath { get; init; }
    public bool ExecutableExists { get; init; } = true;
    public string Command { get; init; } = "";
    public string Name { get; init; } = "";
}

public static class StartupRiskRules
{
    private static readonly string[] InterpreterNames =
    {
        "powershell", "pwsh", "cmd", "mshta", "wscript", "cscript",
    };

    public static RiskLevel Evaluate(StartupRiskInput input)
    {
        if (input.Source is StartupSource.Service or StartupSource.PackagedStartupTask)
        {
            return RiskLevel.Low;
        }

        var suspicious = false;

        if (!string.IsNullOrEmpty(input.ExecutablePath) && !input.ExecutableExists)
        {
            suspicious = true;
        }

        if (input.Signature != SignatureState.SignedTrusted && IsTempPath(input.ExecutablePath))
        {
            suspicious = true;
        }

        if (UsesInterpreter(input.Command))
        {
            suspicious = true;
        }

        if (input.Signature == SignatureState.Unsigned && LooksLikeSystemName(input))
        {
            suspicious = true;
        }

        if (suspicious)
        {
            return RiskLevel.High;
        }

        return input.Scope == ChangeScope.AllUsers || input.Source == StartupSource.ScheduledTask
            ? RiskLevel.Medium
            : RiskLevel.Low;
    }

    private static bool IsTempPath(string? path) =>
        !string.IsNullOrEmpty(path)
        && (path.Contains(@"\AppData\Local\Temp\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\Windows\Temp\", StringComparison.OrdinalIgnoreCase));

    private static bool UsesInterpreter(string command)
    {
        foreach (var token in command.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var name = Path.GetFileNameWithoutExtension(token.Trim('"'));
            if (InterpreterNames.Any(x => name.Equals(x, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool LooksLikeSystemName(StartupRiskInput input)
    {
        var lowered = input.Name.ToLowerInvariant();
        var mimics = lowered.Contains("windows") || lowered.Contains("microsoft")
            || lowered.Contains("defender") || lowered.Contains("security") || lowered.Contains("update");
        if (!mimics)
        {
            return false;
        }

        var path = input.ExecutablePath ?? "";
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return !(path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)
                 || path.StartsWith(programFiles, StringComparison.OrdinalIgnoreCase));
    }
}
