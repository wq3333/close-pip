using System.Text.Json;
using ClosePip.Core;

namespace ClosePip.Tests;

internal static class Program
{
    private static int _passed;
    private static readonly List<string> Failures = [];

    private static int Main()
    {
        Run("default hotkey is bare Esc", TestDefaultHotkey);
        Run("hotkey formatting includes modifiers in canonical order", TestHotkeyFormatting);
        Run("hotkey creation rejects modifier-only and unsupported keys", TestHotkeyCreationErrors);
        Run("hotkey parsing validates key and modifiers", TestHotkeyParsing);
        Run("hotkey matching requires exact modifiers", TestHotkeyMatching);
        Run("title catalog contains official English and Chinese titles", TestTitleCatalogPositives);
        Run("title normalization handles invisible characters and dashes", TestTitleNormalization);
        Run("title catalog rejects ordinary browser window titles", TestTitleCatalogNegatives);
        Run("classifier accepts topmost Edge and Firefox PiP windows", TestClassifierPositives);
        Run("classifier rejects windows that only look similar", TestClassifierNegatives);
        Run("settings defaults when file is missing", TestSettingsMissing);
        Run("settings round-trip and JSON shape", TestSettingsRoundTrip);
        Run("invalid JSON is backed up and defaults restored", TestSettingsInvalidJson);
        Run("invalid hotkey is backed up and defaults restored", TestSettingsInvalidHotkey);
        Run("unsupported settings version is rejected", TestSettingsInvalidVersion);
        Run("unwritable settings path returns failure instead of throwing", TestSettingsSaveFailure);

        Console.WriteLine();
        Console.WriteLine($"Passed: {_passed}, Failed: {Failures.Count}");
        foreach (var failure in Failures)
        {
            Console.WriteLine("FAIL: " + failure);
        }

        return Failures.Count == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine("PASS: " + name);
        }
        catch (Exception ex)
        {
            Failures.Add($"{name}: {ex.Message}");
        }
    }

    private static void TestDefaultHotkey()
    {
        Equal(0x1B, Hotkey.Default.VirtualKey, "default virtual key");
        Equal(HotkeyModifiers.None, Hotkey.Default.Modifiers, "default modifiers");
        Equal("Esc", Hotkey.Default.DisplayText, "default display text");
        Equal("Escape", Hotkey.Default.KeyName, "default stored key name");
    }

    private static void TestHotkeyFormatting()
    {
        True(Hotkey.TryCreate(0x50, HotkeyModifiers.Control | HotkeyModifiers.Alt, out var hotkey, out _),
            "create Ctrl+Alt+P");
        Equal("Ctrl+Alt+P", hotkey.DisplayText, "display");
        Equal("P", hotkey.KeyName, "key name");
        SequenceEqual(new[] { "ctrl", "alt" }, hotkey.ModifierNames, "modifier names");

        True(Hotkey.TryCreate(0x87, HotkeyModifiers.Windows | HotkeyModifiers.Shift | HotkeyModifiers.Control,
            out var f24, out _), "create Ctrl+Shift+Win+F24");
        Equal("Ctrl+Shift+Win+F24", f24.DisplayText, "F24 display");
        SequenceEqual(new[] { "ctrl", "shift", "win" }, f24.ModifierNames, "ordered modifiers");
    }

    private static void TestHotkeyCreationErrors()
    {
        False(Hotkey.TryCreate(0x11, HotkeyModifiers.None, out _, out var modifierError),
            "modifier-only should be rejected");
        True(!string.IsNullOrWhiteSpace(modifierError), "modifier error message");

        False(Hotkey.TryCreate(0xE8, HotkeyModifiers.None, out _, out var unsupportedError),
            "unsupported VK should be rejected");
        True(!string.IsNullOrWhiteSpace(unsupportedError), "unsupported key error message");
    }

    private static void TestHotkeyParsing()
    {
        True(Hotkey.TryParse("Escape", [], out var parsedDefault, out _), "parse default");
        Equal(Hotkey.Default, parsedDefault, "parsed default equality");

        True(Hotkey.TryParse("p", new[] { "CTRL", "alt", "shift", "win" }, out var parsed, out _),
            "parse case-insensitive key and modifiers");
        Equal(new Hotkey(0x50, HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift |
                               HotkeyModifiers.Windows), parsed, "parsed combo");

        False(Hotkey.TryParse("P", new[] { "hyper" }, out _, out _), "unknown modifier");
        False(Hotkey.TryParse("NotAKey", new[] { "ctrl" }, out _, out _), "unknown key");
        False(Hotkey.TryParse(null, [], out _, out _), "null key");
    }

    private static void TestHotkeyMatching()
    {
        var hotkey = new Hotkey(0x50, HotkeyModifiers.Control | HotkeyModifiers.Shift);
        True(hotkey.Matches(0x50, HotkeyModifiers.Control | HotkeyModifiers.Shift), "exact match");
        False(hotkey.Matches(0x50, HotkeyModifiers.Control), "missing shift must not match");
        False(hotkey.Matches(0x50, HotkeyModifiers.Control | HotkeyModifiers.Shift | HotkeyModifiers.Alt),
            "extra alt must not match");
        False(hotkey.Matches(0x51, HotkeyModifiers.Control | HotkeyModifiers.Shift), "wrong key");
    }

    private static void TestTitleCatalogPositives()
    {
        True(PipTitleCatalog.Count >= 100, $"catalog should be broad, got {PipTitleCatalog.Count}");
        foreach (var title in new[]
                 {
                     "Picture in picture",
                     "Picture-in-Picture",
                     "Picture in Picture",
                     "画中画",
                     "畫中畫",
                     "子母畫面",
                     "Bild im Bild",
                     "Bild-im-Bild",
                     "ピクチャー イン ピクチャー",
                     "Picture-in-Picture",
                 })
        {
            True(PipTitleCatalog.ContainsTitle(title), $"expected title to match: {title}");
        }
    }

    private static void TestTitleNormalization()
    {
        Equal("picture in picture", PipTitleCatalog.NormalizeTitle("  PICTURE\u00A0 \tIN-PICTURE\u200B "),
            "normalization result");
        True(PipTitleCatalog.ContainsTitle("Picture in picture\u200B"), "zero-width space");
        True(PipTitleCatalog.ContainsTitle("Picture\u2011in\u2014picture"), "Unicode dashes");
        True(PipTitleCatalog.ContainsTitle("画中画\uFEFF"), "BOM-like formatting char");
        Equal(string.Empty, PipTitleCatalog.NormalizeTitle("   \u200B "), "empty after normalization");
    }

    private static void TestTitleCatalogNegatives()
    {
        foreach (var title in new[]
                 {
                     "",
                     "   ",
                     "YouTube - Picture in picture - Google Chrome",
                     "Picture in picture 2",
                     "Picture in picture - Microsoft Edge",
                     "Picture in Picture settings",
                     "画中画 - Microsoft Edge",
                 })
        {
            False(PipTitleCatalog.ContainsTitle(title), $"unexpected title match: {title}");
        }
    }

    private static void TestClassifierPositives()
    {
        var edge = Traits("msedge.exe", "Chrome_WidgetWin_1", "画中画");
        True(PipWindowClassifier.IsPictureInPicture(edge), "Edge PiP");

        var chrome = Traits("chrome", "Chrome_WidgetWin_0", "Picture in picture");
        True(PipWindowClassifier.IsPictureInPicture(chrome), "Chrome PiP with numbered widget class");

        var firefox = Traits("firefox.exe", "MozillaWindowClass", "Picture-in-Picture");
        True(PipWindowClassifier.IsPictureInPicture(firefox), "Firefox PiP");

        var brave = Traits("brave.exe", "Chrome_WidgetWin_1", "Picture-in-Picture\u200B");
        True(PipWindowClassifier.IsPictureInPicture(brave), "Brave PiP with invisible suffix");
    }

    private static void TestClassifierNegatives()
    {
        False(PipWindowClassifier.IsPictureInPicture(
            Traits("msedge.exe", "Chrome_WidgetWin_1", "画中画") with { IsTopmost = false }),
            "not topmost");
        False(PipWindowClassifier.IsPictureInPicture(
            Traits("msedge.exe", "Chrome_WidgetWin_1", "画中画") with { IsCloaked = true }),
            "cloaked");
        False(PipWindowClassifier.IsPictureInPicture(
            Traits("msedge.exe", "Chrome_WidgetWin_1", "画中画") with { IsMinimized = true }),
            "minimized");
        False(PipWindowClassifier.IsPictureInPicture(
            Traits("msedge.exe", "Chrome_WidgetWin_1", "画中画") with { IsVisible = false }),
            "hidden");
        False(PipWindowClassifier.IsPictureInPicture(
            Traits("msedge.exe", "Chrome_WidgetWin_1", "画中画") with { Width = 0 }),
            "zero width");
        False(PipWindowClassifier.IsPictureInPicture(
            Traits("msedgewebview2.exe", "Chrome_WidgetWin_1", "画中画")),
            "WebView2 is not a supported browser");
        False(PipWindowClassifier.IsPictureInPicture(
            Traits("some-electron-app.exe", "Chrome_WidgetWin_1", "画中画")),
            "unrelated Electron app");
        False(PipWindowClassifier.IsPictureInPicture(
            Traits("firefox.exe", "Chrome_WidgetWin_1", "画中画")),
            "mismatched browser process and class");
        False(PipWindowClassifier.IsPictureInPicture(
            Traits("msedge.exe", "Chrome_WidgetWin_1", "YouTube - Picture in picture - Microsoft Edge")),
            "ordinary browser title");
    }

    private static void TestSettingsMissing()
    {
        WithTempDirectory(dir =>
        {
            var store = new SettingsStore(Path.Combine(dir, "settings.json"));
            var result = store.Load();
            Equal(AppSettings.Default, result.Settings, "defaults");
            Null(result.Notice, "no notice for a missing file");
        });
    }

    private static void TestSettingsRoundTrip()
    {
        WithTempDirectory(dir =>
        {
            var path = Path.Combine(dir, "nested", "settings.json");
            var store = new SettingsStore(path);
            var settings = new AppSettings
            {
                Enabled = false,
                Hotkey = new Hotkey(0x50, HotkeyModifiers.Control | HotkeyModifiers.Alt),
            };
            var save = store.Save(settings);
            True(save.Success, "save should succeed: " + save.Error);
            True(File.Exists(path), "settings file exists");

            var json = File.ReadAllText(path);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            Equal(1, root.GetProperty("version").GetInt32(), "version");
            False(root.GetProperty("enabled").GetBoolean(), "enabled");
            Equal("P", root.GetProperty("hotkey").GetProperty("key").GetString(), "key");
            SequenceEqual(new[] { "ctrl", "alt" },
                root.GetProperty("hotkey").GetProperty("modifiers").EnumerateArray().Select(x => x.GetString()!).ToArray(),
                "modifiers");

            var loaded = store.Load();
            Null(loaded.Notice, "load notice");
            Equal(settings, loaded.Settings, "round-trip");
        });
    }

    private static void TestSettingsInvalidJson()
    {
        WithTempDirectory(dir =>
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{ this is not json");
            var store = new SettingsStore(path);
            var loaded = store.Load();
            Equal(AppSettings.Default, loaded.Settings, "fallback defaults");
            True(!string.IsNullOrWhiteSpace(loaded.Notice), "notice present");
            True(File.Exists(path + ".bad"), "bad file backed up");
            False(File.Exists(path), "invalid original moved away");
        });
    }

    private static void TestSettingsInvalidHotkey()
    {
        WithTempDirectory(dir =>
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path,
                """{"version":1,"enabled":false,"hotkey":{"key":"NotAKey","modifiers":["ctrl"]}}""");
            var store = new SettingsStore(path);
            var loaded = store.Load();
            Equal(AppSettings.Default, loaded.Settings, "fallback defaults");
            True(File.Exists(path + ".bad"), "bad file backed up");
        });
    }

    private static void TestSettingsInvalidVersion()
    {
        WithTempDirectory(dir =>
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path,
                """{"version":99,"enabled":false,"hotkey":{"key":"Escape","modifiers":[]}}""");
            var store = new SettingsStore(path);
            var loaded = store.Load();
            Equal(AppSettings.Default, loaded.Settings, "fallback defaults");
            True(!string.IsNullOrWhiteSpace(loaded.Notice), "notice present");
        });
    }

    private static void TestSettingsSaveFailure()
    {
        WithTempDirectory(dir =>
        {
            var blocker = Path.Combine(dir, "blocker");
            File.WriteAllText(blocker, "a file where a directory is needed");
            var store = new SettingsStore(Path.Combine(blocker, "settings.json"));
            var save = store.Save(AppSettings.Default);
            False(save.Success, "save must fail");
            True(!string.IsNullOrWhiteSpace(save.Error), "error text present");
        });
    }

    private static WindowTraits Traits(string process, string className, string title) =>
        new(
            ProcessName: process,
            ClassName: className,
            Title: title,
            IsVisible: true,
            IsMinimized: false,
            IsCloaked: false,
            IsTopmost: true,
            Width: 480,
            Height: 270);

    private static void WithTempDirectory(Action<string> test)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ClosePip.Tests." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            test(dir);
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // Best effort cleanup.
            }
        }
    }

    private static void True(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void False(bool condition, string message) => True(!condition, message);

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"{what}: expected <{expected}>, got <{actual}>");
        }
    }

    private static void Null(object? value, string what)
    {
        if (value is not null) throw new Exception($"{what}: expected null, got <{value}>");
    }

    private static void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what)
    {
        if (!expected.SequenceEqual(actual))
        {
            throw new Exception($"{what}: expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}]");
        }
    }
}
