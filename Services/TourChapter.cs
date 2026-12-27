namespace AstraBrew_Launcher.Services;

// 一个连续的教程，章节、上一步和目录跳转共用同一份顺序。页面和目标控件由测试对照 XAML 校验。
internal sealed record TourStep(string Target, string Topic, string? Hint = null)
{
    internal string TitleKey => $"Setup.Tour.{Topic}.Title";
    internal string HintKey => $"Setup.Tour.{Hint ?? Topic}.Hint";
}

internal sealed record TourChapter(string Route, string LabelKey, params TourStep[] Steps)
{
    internal static TourChapter[] Create(bool native, bool installed, bool shared, bool simple, string launch) =>
    [
        new("dashboard", "Shell.Nav.Dashboard.Content",
            new("ServiceActions", "Launch", installed ? launch : "Missing"),
            new("VersionCombo", "Instance", installed ? "Instance" : "Add"),
            new("ModeChoices", "Modes", native ? "NativeMode" : "SillyModes")),
        new("versions", "Shell.Nav.Versions.Content",
            new("EngineChoices", "Versions"),
            new("VersionChannels", "Channels", native ? "NativeChannels" : "SillyChannels"),
            new("LocalTab", "Local")),
        new("tavern", "Shell.Nav.Tavern.Content",
            native ? new("NativeFolders", "Config", "TauriConfig") : new("SimplePortBox", "Config", "SillyConfig"),
            native ? new("NativeLocation", "Location") : new("SimpleLanToggle", "Access")),
        new("resources", "Shell.Nav.Resources.Content",
            new("ResourceTabs", "Library", shared ? "Shared" : "Private"),
            new("ImportButton", "Resources"),
            new("WorkbenchButton", "Edit")),
        new("workbench", "Setup.Tour.Workbench.Label",
            new("DescriptionEditor", "Editor"),
            new("SaveStatePanel", "Save")),
        new("extensions", "Shell.Nav.Extensions.Content",
            new("InstallExtension", "Install"),
            new("SearchBox", "Extensions", native ? "TauriExtensions" : "SillyExtensions")),
        new("console", "Shell.Nav.Console.Content",
            new("StatusPill", "Console"),
            new("ExportButton", "Export")),
        new("logs", "Shell.Nav.Logs.Content",
            new("LogAreas", "Logs"),
            new("RangePicker", "Filter")),
        new("settings", "Shell.Nav.Settings.Content",
            new("SettingSearch", "Search"),
            native ? new("BackgroundSwitch", "Background") : launch == "Server"
                ? new("BackgroundSwitch", "Background", "ServerBackground") : new("StartModePicker", "DefaultMode"),
            simple && !native ? new("SettingsLevels", "Level") : new("DataLocationPicker", "Storage"),
            new("RecheckEnvironmentButton", "Runtime", native ? "NativeRuntime" : "SillyRuntime")),
        new("about", "Shell.Nav.About.Content",
            new("CheckUpdateButton", "Update"),
            new("DocsRowButton", "Help"))
    ];
}
