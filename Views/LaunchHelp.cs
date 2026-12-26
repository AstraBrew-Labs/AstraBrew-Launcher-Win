using AstraBrew_Launcher.Services;

namespace AstraBrew_Launcher.Views;

internal static class LaunchHelp
{
    internal static string? Label(TavernActionState action) => action.Block switch
    {
        LaunchBlock.Runtime => L.Get("Dashboard.Help.Runtime"),
        LaunchBlock.Instance => L.Get("Dashboard.Help.Install"),
        LaunchBlock.Dependencies => L.Get("Dashboard.Help.Repair"),
        _ when action.State == TavernRunState.Failed ||
            action.State == TavernRunState.Starting && TavernRuntime.WaitSeconds >= 10 => L.Get("Dashboard.Help.Console"),
        _ => null
    };

    internal static void Open()
    {
        switch (AppReadiness.Actions.Block)
        {
            case LaunchBlock.Runtime:
                SettingsPage.OpenRuntimeSection();
                App.MainWindow?.NavigateTo("settings");
                break;
            case LaunchBlock.Instance:
            case LaunchBlock.Dependencies:
                VersionPage.FocusCurrent = true;
                App.MainWindow?.NavigateTo("versions");
                break;
            default:
                App.MainWindow?.NavigateTo("console");
                break;
        }
    }
}
