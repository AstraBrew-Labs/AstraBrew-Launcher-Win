using AstraBrew_Launcher.Services;
using System.Xml.Linq;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

if (args is ["--pm2-fixture", var pipeName])
{
    using var server = new System.IO.Pipes.NamedPipeServerStream(pipeName);
    _ = Task.Run(() =>
    {
        while (true)
        {
            server.WaitForConnection();
            server.ReadByte();
            server.Disconnect();
        }
    });
    Console.WriteLine("ready");
    Console.ReadLine();
    return;
}

if (args is ["--native-fixture"])
{
    Console.WriteLine("ready");
    Console.ReadLine();
    return;
}

// Local stubs for the source checkout; no package manager, network or upstream code is used.
if (args is ["--dev-window-fixture"]) { Thread.Sleep(15000); return; }
if (args is ["-c", "credential.helper=", ..] && args.Contains("core.longpaths=true"))
{
    string hash = new('a', 40);
    if (args.Contains("ls-remote")) Console.WriteLine(hash + "\trefs/heads/dev");
    else if (args.Contains("rev-parse")) Console.WriteLine(hash);
    else if (args.Contains("clone"))
    {
        Directory.CreateDirectory(Path.Combine(args[^1], ".git"));
        File.WriteAllText(Path.Combine(args[^1], "package.json"), """{"scripts":{"tauri:dev":"fixture"}}""");
    }
    else throw new InvalidOperationException("unknown fixture command");
    return;
}
TauriTests.Run();
CheckTourChapters();

static void CheckTourChapters()
{
    var assembly = typeof(TourChapter).Assembly;
    XDocument Read(string name)
    {
        using var stream = assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException(name);
        return XDocument.Load(stream);
    }
    var translations = new[] { "zh-CN", "en-US" }.Select(language =>
        Read($"SettingsSearch.{language}.xml").Descendants("data")
            .Where(data => !string.IsNullOrWhiteSpace(data.Element("value")?.Value))
            .Select(data => data.Attribute("name")!.Value).ToHashSet()).ToArray();
    void Translated(string key) => Check(translations.All(keys => keys.Contains(key)), $"Missing tour translation: {key}");
    Translated("Setup.Tour.Intro.Hint");
    string[] routes = ["dashboard", "versions", "tavern", "resources", "workbench", "extensions", "console", "logs", "settings", "about"];
    string[] pages = ["Dashboard", "Version", "TavernConfig", "Resources", "Workbench", "Extensions", "Console", "Logs", "Settings", "About"];
    var name = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");
    var controls = routes.Zip(pages).ToDictionary(pair => pair.First, pair =>
        Read($"Tour.{pair.Second}Page.xaml").Descendants().Attributes(name).Select(attr => attr.Value).ToArray());
    foreach (var launch in new[] { "Browser", "Desktop", "Server", "Tauri" })
    foreach (var installed in new[] { true, false })
    foreach (var shared in new[] { true, false })
    foreach (var simple in new[] { true, false })
    {
        bool native = launch == "Tauri";
        var tour = TourChapter.Create(native, installed, shared, simple, launch);
        Check(tour.Select(chapter => chapter.Route).SequenceEqual(routes), "Tour must cover each page in order");
        Check(tour.Sum(chapter => chapter.Steps.Length) == 25, "Unexpected tour length");
        Check(tour[0].Steps[0].Hint == (installed ? launch : "Missing"), "Tour launch state");
        Check(tour[2].Steps[0].Target == (native ? "NativeFolders" : "SimplePortBox"), "Tour engine configuration");
        Check(tour[3].Steps[0].Hint == (shared ? "Shared" : "Private"), "Tour resource scope");
        Check(tour[8].Steps[1].Target == (native || launch == "Server" ? "BackgroundSwitch" : "StartModePicker"), "Tour launch options");
        Check(tour[8].Steps[2].Target == (simple && !native ? "SettingsLevels" : "DataLocationPicker"), "Tour visible settings");
        foreach (var chapter in tour)
        {
            Translated(chapter.LabelKey);
            foreach (var step in chapter.Steps)
            {
                Translated(step.TitleKey);
                Translated(step.HintKey);
                Check(controls[chapter.Route].Count(id => id == step.Target) == 1, $"Invalid tour anchor {chapter.Route}/{step.Target}");
            }
        }
    }
    Console.WriteLine("PASS: 32 launcher tour variants, page anchors and both languages");
}

var menu = new TourBounds(0, 580, 218, 40).Spotlight(1000, 620);
Check(new TourBounds(0, 50, 220, 40).Spotlight(1000, 620, -2) == new TourBounds(2, 52, 216, 36), "inset nav item");
Check(menu == new TourBounds(0, 574, 224, 46), "clip spotlight to content");
Check(menu.PlaceCard(1000, 620, 364, 219) == (240, 389), "keep tip beside bottom menu");
Check(new TourBounds(300, 600, 100, 20).Spotlight(600, 400) == default, "hidden control");
Check(default(TourBounds).PlaceCard(600, 400, 364, 200) == (118, 100), "center without a target");
foreach (var (width, height) in new[] { (560, 420), (800, 540), (1200, 700) })
{
    foreach (var top in new[] { 8, height - 44 })
    {
        var spot = new TourBounds(width / 2 - 110, top, 220, 36).Spotlight(width, height);
        var (x, y) = spot.PlaceCard(width, height, 364, 230);
        Check(x >= 12 && y >= 12 && x + 364 <= width - 12 && y + 230 <= height - 12, "tour card outside viewport");
        Check(x + 364 <= spot.X || x >= spot.Right || y + 230 <= spot.Y || y >= spot.Bottom, "tip covers target");
    }
}
foreach (var row in new[] { new TourBounds(252, 230, 526, 50), new TourBounds(239, 242, 329, 50) })
{
    double h = row.CardHeightLimit(833, 517, 400);
    var (_, y) = row.PlaceCard(833, 517, 400, h);
    Check(h >= 180 && (y + h <= row.Y || y >= row.Bottom), "Compact tour must not obscure tabs");
}
Console.WriteLine("PASS: launcher tour placement, clipping and fallback");

var wheel = new PageWheel();
Check(wheel.Move(15, 29, -120) == 16 && wheel.Move(16, 29, 120) == 15, "wheel direction");
Check(wheel.Move(0, 29, 120) == 0 && wheel.Move(28, 29, -120) == 28, "wheel boundaries");
Check(wheel.Move(2, 4, -360) == 3 && wheel.Move(2, 4, 360) == 0, "wheel clamp");
Check(wheel.Move(0, 1, -120) == 0, "one page");
Check(wheel.Move(1, 6, -40) == 1 && wheel.Move(1, 6, -80) == 2, "high resolution wheel");
Check(wheel.Move(1, 6, -60) == 1 && wheel.Move(1, 6, 120) == 0, "direction reversal");
wheel.Move(2, 6, 90);
wheel.Reset();
Check(wheel.Move(2, 6, 30) == 2, "pointer exit clears partial wheel step");
Console.WriteLine("PASS: pager wheel directions, high resolution input, boundaries and reset");

var cache = new SingleFlight<string, int>(TimeSpan.FromSeconds(30));
var slow = new TaskCompletionSource<int>();
var first = cache.GetAsync("A", false, () => slow.Task, out _);
Parallel.For(0, 100, i => Check(ReferenceEquals(first, cache.GetAsync("A", i % 2 == 0,
    () => Task.FromResult(99), out _)), "duplicate probe"));
Check(await cache.GetAsync("B", false, () => Task.FromResult(2), out _) == 2, "B");
var last = cache.GetAsync("A", false, () => Task.FromResult(3), out _);
slow.SetResult(1);
Check(await first == 1 && await last == 3 && cache.IsCurrent(last), "ABA");
Check(await cache.GetAsync("A", false, () => Task.FromResult(4), out _) == 3, "cache hit");
Check(await cache.GetAsync("A", true, () => Task.FromResult(4), out _) == 4, "force");
cache.Invalidate();
try { await cache.GetAsync("A", false, () => throw new IOException(), out _); throw new Exception("no failure"); }
catch (IOException) { }
Check(await cache.GetAsync("A", false, () => Task.FromResult(5), out _) == 5, "retry");
var unavailable = cache.GetAsync("A", true, () => Task.FromResult(-1), out _, value => value >= 0);
Check(await unavailable == -1 && cache.IsCurrent(unavailable), "failure must finish the current UI request");
Check(await cache.GetAsync("A", false, () => Task.FromResult(6), out _) == 6 && !cache.IsCurrent(unavailable), "uncacheable retry");
Console.WriteLine("PASS: concurrent reuse, ABA, force, invalidate and retry");

foreach (var state in Enum.GetValues<TavernRunState>())
for (int mask = 0; mask < 8; mask++)
{
    var action = TavernActionState.Evaluate(state, (mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0);
    Check(action.CanStop == (state == TavernRunState.Running), "stop must remain available");
    Check(action.CanStart == (mask == 7 && state is not TavernRunState.Starting and not TavernRunState.Stopping), "launch guard");
}
Console.WriteLine("PASS: 48 launch states");

foreach (var state in Enum.GetValues<TavernRunState>())
{
    var port = new TavernPortState(state, 11451);
    bool editable = state is TavernRunState.NotStarted or TavernRunState.Stopped or TavernRunState.Failed;
    Check(port.Locked == !editable, $"port edit lock: {state}");
    const string yaml = "port: 11451 # service\nbrowserLaunch:\n  port: 8000";
    Check(port.AllowsReplacement(yaml, "port: 11451\nbrowserLaunch:\n  port: 8080"), "other fields remain editable");
    Check(port.AllowsReplacement(yaml, "port: 8000") == editable, $"replace port via config: {state}");
    Check(port.AllowsReplacement(yaml, "browserLaunch:\n  port: 11451") == editable, "nested port is not a listener");
    Check(port.ShouldProbe(11451) == editable, $"own or stale port: {state}");
    Check(port.ShouldProbe(11452) == (editable || state == TavernRunState.Running), $"other port: {state}");
}
Console.WriteLine("PASS: port lock, self-listener exemption and external conflict detection");

Check(SettingsSearch.Matches("字体 FONT", "界面字体", null, "Font family"), "bilingual search");
Check(!SettingsSearch.Matches("字体 代理", "界面字体", null, "Font family"), "unrelated setting");
string names = SettingsSearch.Terms("Settings.Row.Font.Title", "");
Check(SettingsSearch.Matches("字体 font", null, null, names), "both resw sources must be searchable");
Check(SettingsSearch.TitleRank("代理", "Settings.Row.ProxyMode.Title") >
    SettingsSearch.TitleRank("代理", "Settings.Row.ReverseProxy.Title"), "prefer bilingual title prefix");
Check(SettingsSearch.TitleRank("appearance theme", "Settings.Row.Theme.Title") == 3, "English exact title");
string descriptions = SettingsSearch.Terms("Settings.Row.Theme.Title", "Settings.Row.Theme.Description");
Check(SettingsSearch.Matches("theme 主题 配色 recolors", null, null, descriptions), "theme search");
Check(SettingsSearch.Matches("导览 tour", null, null, SettingsSearch.Terms("Settings.Row.LauncherTour.Title", "Settings.Row.LauncherTour.Description")),
    "Launcher tour must be searchable in both languages");
Console.WriteLine("PASS: bilingual resw settings search");

var temp = Directory.CreateTempSubdirectory("astra-library-test-");
try
{
    string a = temp.CreateSubdirectory("A").FullName;
    string b = temp.CreateSubdirectory("B").FullName;
    var books = Directory.CreateDirectory(Path.Combine(a, "worlds"));
    var gate = new TaskCompletionSource<LibrarySnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    TavernLibrary.Read = c => { c.SaveCharacters = c.SaveWorlds = true; started.SetResult(); return gate.Task; };
    var old = LibraryCache.EnsureLoadedAsync(a);
    await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Check(old == LibraryCache.EnsureLoadedAsync(a), "duplicate scan");
    using var leftPage = new CancellationTokenSource();
    var waiting = old.WaitAsync(leftPage.Token);
    leftPage.Cancel();
    try { await waiting; } catch (OperationCanceledException) { }
    var token = TavernLibrary.ScanToken;
    Check(waiting.IsCanceled && !token.IsCancellationRequested, "leaving page preserves shared scan");
    LibraryCache.Invalidate();
    Check(token.IsCancellationRequested, "obsolete scan stops reading files");
    TavernLibrary.Read = c => Task.FromResult(new LibrarySnapshot(c.Root));
    await LibraryCache.EnsureLoadedAsync(b);
    var current = LibraryCache.EnsureLoadedAsync(a);
    await current;
    var watcher = LibraryWatcher.Current;
    gate.SetResult(new LibrarySnapshot(a));
    await old;
    Check(LibraryCache.Current(current) && !LibraryCache.Current(old) && LibraryIndex.Writes == 0, "late result");
    Check(ReferenceEquals(watcher, LibraryWatcher.Current), "late watcher");
    LibraryCache.RefreshChats();
    var afterRefresh = await LibraryCache.EnsureLoadedAsync(a);
    Check(!ReferenceEquals(afterRefresh.Chats, current.Result.Chats), "refresh chats");
    Check(LibraryCache.ChatsFresh(300, 60299) && !LibraryCache.ChatsFresh(300, 60300), "chat expiry boundary");
    L.CurrentTag = "en-US";
    Check(!LibraryCache.TryGet(a, out _), "language invalidation");
    var english = await LibraryCache.EnsureLoadedAsync(a);
    Check(!ReferenceEquals(afterRefresh.Chats, english.Chats), "chat language");
    var file = Path.Combine(books.FullName, "fixture.json");
    foreach (bool create in new[] { true, false })
    {
        if (create) File.WriteAllText(file, "{}"); else File.Delete(file);
        for (int i = 0; i < 100 && LibraryCache.TryGet(a, out _); i++) await Task.Delay(50);
        Check(!LibraryCache.TryGet(a, out _), "off-page file change");
        var changed = await LibraryCache.EnsureLoadedAsync(a);
        Check(!ReferenceEquals(english, changed) && ReferenceEquals(english.Chats, changed.Chats), "static changes reuse chat data");
    }
    LibraryCache.RefreshChats(onlyIfStale: true);
    Check(LibraryCache.TryGet(a, out var recent) && ReferenceEquals(recent.Chats, english.Chats), "quick re-entry avoids scan");
    LibraryCache.Invalidate();
    var manual = await LibraryCache.EnsureLoadedAsync(a);
    Check(!ReferenceEquals(english.Chats, manual.Chats), "manual rescan bypasses chat reuse");
    LibraryCache.OnFilesChanged(LibraryWatcher.Current!);
    var pending = new TaskCompletionSource<LibrarySnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
    var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    TavernLibrary.Read = c => { reading.SetResult(); return pending.Task; };
    var stale = LibraryCache.EnsureLoadedAsync(a);
    await reading.Task.WaitAsync(TimeSpan.FromSeconds(5));
    LibraryCache.RefreshChats();
    TavernLibrary.Read = c => Task.FromResult(new LibrarySnapshot(c.Root));
    var fresh = LibraryCache.EnsureLoadedAsync(a);
    await fresh;
    pending.SetResult(new LibrarySnapshot(a));
    await stale;
    Check(ReferenceEquals(stale.Result.Chats, manual.Chats) && LibraryCache.Current(fresh) &&
        !ReferenceEquals(stale.Result.Chats, fresh.Result.Chats), "runtime change during rescan");
    LibraryCache.OnFilesChanged(LibraryWatcher.Current!);
    Check(!ReferenceEquals(fresh.Result.Chats, (await LibraryCache.EnsureLoadedAsync(b)).Chats), "root isolation");
    LibraryCache.Invalidate();
    TavernLibrary.Read = c => Task.FromResult(new LibrarySnapshot(c.Root, "error"));
    await LibraryCache.EnsureLoadedAsync(b);
    Check(!LibraryCache.TryGet(b, out _), "error snapshot");
    TavernLibrary.Read = c => Task.FromResult(new LibrarySnapshot(c.Root));
    Check((await LibraryCache.EnsureLoadedAsync(b)).Error == null, "retry failed read");
    var missing = Path.Combine(a, "future", "data", "default-user");
    await LibraryCache.EnsureLoadedAsync(missing);
    Directory.CreateDirectory(Path.Combine(missing, "characters"));
    for (int i = 0; i < 100 && LibraryCache.TryGet(missing, out _); i++) await Task.Delay(50);
    Check(!LibraryCache.TryGet(missing, out _), "first creation of nested data directory");
    await LibraryCache.EnsureLoadedAsync(missing);
    File.WriteAllText(Path.Combine(missing, "characters", "new.json"), "{}");
    for (int i = 0; i < 100 && LibraryCache.TryGet(missing, out _); i++) await Task.Delay(50);
    Check(!LibraryCache.TryGet(missing, out _), "watch newly created directory after rebind");
    Console.WriteLine("PASS: real file watcher, rebind, language, cancellation, late index/scan, chat reuse and refresh, failure retry");

    var user = temp.CreateSubdirectory("presets").FullName;
    var other = Directory.CreateDirectory(Path.Combine(user, "TextGen Settings")).FullName;
    File.WriteAllText(Path.Combine(other, "same.json"), "{}");
    Check(!LibraryFiles.Presets(user).Any(), "missing OpenAI Settings must not fall back to TextGen");
    var folder = Path.Combine(user, "OpenAI Settings");
    Check(LibraryFiles.PresetDirectory(user) == folder && !Directory.Exists(folder), "import target before first import");
    await LibraryCache.EnsureLoadedAsync(user);
    Directory.CreateDirectory(folder);
    var preset = Path.Combine(folder, "same.json");
    File.WriteAllText(preset, "{\"chat_completion_source\":\"claude\"}");
    File.WriteAllText(Path.Combine(folder, "notes.txt"), "");
    File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "nested")).FullName, "child.json"), "{}");
    for (int i = 0; i < 100 && LibraryCache.TryGet(user, out _); i++) await Task.Delay(50);
    Check(!LibraryCache.TryGet(user, out _), "watch first OpenAI Settings creation");
    await LibraryCache.EnsureLoadedAsync(user);
    foreach (string name in new[] { "TextGen Settings", "KoboldAI Settings", "NovelAI Settings", "Custom OpenAI Settings" })
    {
        var ignored = Directory.CreateDirectory(Path.Combine(user, name));
        File.WriteAllText(Path.Combine(ignored.FullName, "same.json"), "{}");
    }
    await Task.Delay(950);
    Check(LibraryCache.TryGet(user, out _), "other preset directories should not invalidate the cache");
    Check(LibraryFiles.Presets(user).SequenceEqual(new[] { preset }), "only direct OpenAI Settings JSON files");
    File.Delete(preset);
    for (int i = 0; i < 100 && LibraryCache.TryGet(user, out _); i++) await Task.Delay(50);
    Check(!LibraryCache.TryGet(user, out _) && !LibraryFiles.Presets(user).Any(), "last OpenAI preset removed");
    Console.WriteLine("PASS: OpenAI Settings only, import target and watcher isolation");
}
finally
{
    LibraryCache.Invalidate();
    LibraryWatcher.Stop();
    temp.Delete(true);
}

int mapped = 0;
var projected = new ProjectedList<int, string>(Enumerable.Range(0, 10000).ToArray(), i => { mapped++; return i.ToString(); });
Check(projected.Count == 10000 && mapped == 0, "unopened category");
Check(projected[9999] == "9999" && projected[9999] == "9999" && mapped == 1, "project once");
Console.WriteLine("PASS: 10,000 records, lazy detail projection");

var logs = new ConsoleBuffer<int>(2000);
for (int i = 0; i < 10000; i++) logs.Enqueue(i);
Check(logs.Count == 2000, "log capacity");
for (int i = 8000; i < 10000; i++) Check(logs.TryDequeue(out var row) && row == i, "log order");
logs.Enqueue(1);
logs.Clear();
logs.Enqueue(2);
Check(logs.Count == 1 && logs.TryDequeue(out var newest) && newest == 2, "reset logs");
Console.WriteLine("PASS: log overflow, order, reset");

var archiveDir = Directory.CreateTempSubdirectory("astra-console-test-");
try
{
    RuntimeLog.FolderPath = archiveDir.FullName;
    Check(ConsoleArchive.Load(2000).Count == 0, "missing archive");
    File.WriteAllLines(ConsoleArchive.FilePath, Enumerable.Range(0, 2010)
        .Select(i => $"2026-01-01 12:34:56.123 OUT   fixture {i}").Append("malformed"));
    ConsoleArchive.Append("WARN", "fixture warning");
    var history = ConsoleArchive.Load(2000);
    Check(history.Count == 2000 && history[0].Text == "fixture 11" && history[^1].Kind == TavernLogKind.Warning,
        "archive cap and severity");
    var message = new TavernLogEntry(DateTime.Now, TavernLogKind.System, "") { Key = "Run.Log.Ready" };
    L.CurrentTag = "zh-CN";
    string firstLanguage = message.Display;
    L.CurrentTag = "en-US";
    Check(firstLanguage != message.Display && history[0].Display == "fixture 11", "localize only keyed log messages");
    Console.WriteLine("PASS: console archive, malformed input, history limit, language change");
}
finally { archiveDir.Delete(true); }
