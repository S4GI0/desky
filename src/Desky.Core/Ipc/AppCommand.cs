namespace Desky.Core.Ipc;

public enum AppAction { Show, Background, QuickSwitch, Switch, SwitchToUniversal, SwitchToLocal, PrepareUninstall, Exit }

/// <summary>
/// The complete set of things another process can ask a running Desky to do. Used for the command line, jump lists, the right-click menu and the pipe.
/// Profiles are addressed by id, never by path, so a caller can't point the desktop at an arbitrary folder.
/// </summary>
public sealed record AppCommand(AppAction Action, Guid? ProfileId = null, bool Quiet = false)
{
    public static AppCommand? Parse(IReadOnlyList<string> args)
    {
        var quiet = args.Contains("--quiet");
        var rest = args.Where(a => a != "--quiet").ToList();
        return rest switch
        {
            [] => new(AppAction.Show, null, quiet),
            ["--background"] => new(AppAction.Background, null, quiet),
            ["--quick-switch"] => new(AppAction.QuickSwitch, null, quiet),
            // These two say where to go instead of "the other one", so a menu that is out of date can't lead to the wrong desktop.
            ["--switch-universal"] => new(AppAction.SwitchToUniversal, null, quiet),
            ["--switch-local"] => new(AppAction.SwitchToLocal, null, quiet),
            ["--prepare-uninstall"] => new(AppAction.PrepareUninstall, null, quiet),
            ["--exit"] => new(AppAction.Exit, null, quiet),
            ["--switch", var id] when Guid.TryParseExact(id, "D", out var guid) => new(AppAction.Switch, guid, quiet),
            _ => null,
        };
    }

    public string ToArguments() => (Action switch
    {
        AppAction.Show => "",
        AppAction.Background => "--background",
        AppAction.QuickSwitch => "--quick-switch",
        AppAction.SwitchToUniversal => "--switch-universal",
        AppAction.SwitchToLocal => "--switch-local",
        AppAction.PrepareUninstall => "--prepare-uninstall",
        AppAction.Exit => "--exit",
        AppAction.Switch => $"--switch {ProfileId:D}",
        _ => throw new InvalidOperationException(),
    } + (Quiet ? " --quiet" : "")).Trim();
}
