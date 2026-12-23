using System.Text.Json;
using ClosePip.Core;
using ClosePip.Interop;

namespace ClosePip.Tests;

internal static class Program
{
    private static int _passed;
    private static readonly List<string> Failures = [];

    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--probe") return Probe(args[1]);
        if (args.Length == 1 && args[0] == "--scan") return Scan();
        if (args.Length == 1 && args[0] == "--close") return CloseLive();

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
        Run("document PiP accepts Chromium frames with browser-owned controls", TestDocumentPipPositives);
        Run("document PiP rejects incomplete evidence and ordinary frames", TestDocumentPipNegatives);
        Run("UIA probe treats unavailable windows as no evidence", TestUiaProbeFailure);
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

    private static int Probe(string rawHandle)
    {
        if (!long.TryParse(rawHandle, out var value) || value == 0)
        {
            Console.WriteLine("Usage: ClosePip.Tests --probe <decimal HWND>");
            return 2;
        }

        var evidence = new UiaDocumentPipProbe().Probe(new IntPtr(value));
        Console.WriteLine(
            $"close={evidence.HasCloseButton}, backToTab={evidence.HasBackToTabButton}, origin={evidence.HasOriginControl}");
        return evidence.HasCloseButton ? 0 : 1;
    }

    private static int Scan()
    {
        var windows = PipDetector.FindAll();
        Console.WriteLine($"count={windows.Count}");
        foreach (var window in windows)
        {
            Console.WriteLine($"{window.Kind}: hwnd=0x{window.Handle.ToInt64():X} process={window.ProcessName} title={window.Title}");
        }

        return windows.Count > 0 ? 0 : 1;
    }

    private static int CloseLive()
    {
        using var scanner = new PipScanner();
        using var service = new PipCloseService(scanner);
        var result = service.CloseTopmostAsync().GetAwaiter().GetResult();
        Console.WriteLine(
            $"outcome={result.Outcome} kind={result.Window?.Kind} message={result.Message ?? "<none>"}");
        return result.Outcome == CloseOutcome.Closed ? 0 : 1;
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

    private static void TestDocumentPipPositives()
    {
        var complete = new DocumentPipEvidence(
            HasCloseButton: true,
            HasBackToTabButton: true,
            HasOriginControl: true);
        var edge = DocumentTraits("msedge.exe", "Chrome_WidgetWin_1", "斗鱼PUBG路人王正式开启_铁饼GO直播");

        True(PipWindowClassifier.IsDocumentPictureInPicture(edge, complete), "Edge document PiP");
        True(PipWindowClassifier.IsDocumentPictureInPicture(
                DocumentTraits("chrome.exe", "Chrome_WidgetWin_0", "任意网页标题"),
                complete with { HasBackToTabButton = false }),
            "Chrome document PiP with return-to-tab disabled");
        True(PipWindowClassifier.IsDocumentPictureInPicture(
                DocumentTraits("brave.exe", "Chrome_WidgetWin_1", "任意网页标题"),
                complete with { HasOriginControl = false }),
            "Brave document PiP with back-to-tab and close controls");
    }

    private static void TestDocumentPipNegatives()
    {
        var complete = new DocumentPipEvidence(
            HasCloseButton: true,
            HasBackToTabButton: true,
            HasOriginControl: true);
        var edge = DocumentTraits("msedge.exe", "Chrome_WidgetWin_1", "任意网页标题");

        False(PipWindowClassifier.IsDocumentPictureInPicture(edge, DocumentPipEvidence.None),
            "no browser frame controls");
        False(PipWindowClassifier.IsDocumentPictureInPicture(
                edge, complete with { HasBackToTabButton = false, HasOriginControl = false }),
            "close button alone");
        False(PipWindowClassifier.IsDocumentPictureInPicture(
                edge with { HasResizeFrame = false }, complete),
            "missing resizable PiP frame");
        False(PipWindowClassifier.IsDocumentPictureInPicture(
                edge with { HasMinimizeBox = true }, complete),
            "normal minimize box");
        False(PipWindowClassifier.IsDocumentPictureInPicture(
                edge with { HasMaximizeBox = true }, complete),
            "normal maximize box");
        False(PipWindowClassifier.IsDocumentPictureInPicture(
                edge with { IsTopmost = false }, complete),
            "not topmost");
        False(PipWindowClassifier.IsDocumentPictureInPicture(
                edge with { IsCloaked = true }, complete),
            "cloaked");
        False(PipWindowClassifier.IsDocumentPictureInPicture(
                edge with { IsMinimized = true }, complete),
            "minimized");
        False(PipWindowClassifier.IsDocumentPictureInPicture(
                edge with { Width = 0 }, complete),
            "zero width");
        False(PipWindowClassifier.IsDocumentPictureInPicture(
                DocumentTraits("firefox.exe", "Chrome_WidgetWin_1", "任意网页标题"), complete),
            "Firefox is not a Chromium Views frame");
        False(PipWindowClassifier.IsDocumentPictureInPicture(
                DocumentTraits("some-electron-app.exe", "Chrome_WidgetWin_1", "任意网页标题"), complete),
            "unrelated Chromium shell");
        False(PipWindowClassifier.IsDocumentPictureInPicture(
                DocumentTraits("msedgewebview2.exe", "Chrome_WidgetWin_1", "任意网页标题"), complete),
            "WebView2 is not a supported browser");
        False(PipWindowClassifier.IsDocumentPictureInPicture(
                DocumentTraits("msedge.exe", "MozillaWindowClass", "任意网页标题"), complete),
            "mismatched process and window class");
    }

    private static void TestUiaProbeFailure()
    {
        var probe = new UiaDocumentPipProbe();
        Equal(DocumentPipEvidence.None, probe.Probe(IntPtr.Zero), "zero handle");
        False(probe.Probe(new IntPtr(0x7FFFFFF0)).HasCloseButton, "invalid window handle");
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

    private static WindowTraits DocumentTraits(string process, string className, string title) =>
        Traits(process, className, title) with
        {
            HasResizeFrame = true,
            HasMinimizeBox = false,
            HasMaximizeBox = false,
        };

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
