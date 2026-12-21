using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using FuriganaReader.Core;
using FuriganaReader.Native;
using KamiToolKit;
using FuriganaReader.Overlay;
using FuriganaReader.Windows;

namespace FuriganaReader;

public sealed class Plugin : IAsyncDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] internal static IKeyState KeyState { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;

    private const string CommandName = "/furigana";

    public Configuration Configuration { get; init; }

    public FuriganaService Furigana { get; }
    public Meanings Meanings { get; }
    public FuriganaOverlay Overlay { get; }
    public TextCapture Capture { get; }
    public NameplateFurigana Nameplates { get; }

    public readonly WindowSystem WindowSystem = new("FuriganaReader");
    private ConfigWindow ConfigWindow { get; init; }
    private DebugWindow DebugWindow { get; init; }
    private DictionaryWindow DictionaryWindow { get; init; }

    /// <summary>The Kanji List, a native game window (KamiToolKit). Created once KamiToolKit is ready.</summary>
    private KanjiListAddon? KanjiList { get; set; }

    /// <summary>The Kanji List as a plugin (ImGui) window, the other style.</summary>
    private KanjiListWindow KanjiListWindow { get; init; }
    private LearnWindow LearnWindow { get; init; }
    private LearnWindow ParticlesWindow { get; init; }
    private RadicalsWindow RadicalsWindow { get; init; }
    private StudyGuideWindow RadicalsGuide { get; init; }
    private StudyGuideWindow KanjiGuide { get; init; }
    private WordsWindow WordsWindow { get; init; }
    private ChangelogWindow ChangelogWindow { get; init; }

    /// <summary>Renders the big kanji of the Kanji List into textures.</summary>
    public BigKanjiTextures BigKanji { get; } = new();

    /// <summary>Renders kanji parts into textures for the native Kanji List.</summary>
    public PartTextures PartTextures { get; }

    /// <summary>The kanji the user has learned (see the Kanji List window).</summary>
    public static KnownKanji Known { get; private set; } = null!;

    /// <summary>The vocabulary words the user has learned (see the Vocabulary window).</summary>
    public static KnownWords KnownWords { get; private set; } = null!;

    /// <summary>The JLPT kanji lists, loaded the first time the Kanji List window opens.</summary>
    public KanjiData Kanji { get; } = new();

    /// <summary>The parts chosen in a Kanji List's radicals panel, and the kanji that have them.</summary>
    public PartSearch PartSearch { get; }
    public WordList Words { get; } = new();
    private ShippedDictionaryWindow ShippedDictionaryWindow { get; init; }

    public Plugin()
    {
        MigrateFromSamplePlugin();
        var savedConfig = PluginInterface.GetPluginConfig() as Configuration;
        Configuration = savedConfig ?? new Configuration();

        Known = new KnownKanji(Configuration);
        PartTextures = new PartTextures(() => Kanji.Parts.Select(p => p.Shown));
        PartSearch = new PartSearch(Kanji);
        KnownWords = new KnownWords(Configuration);

        // Loads the override files and starts loading the dictionary in the background.
        Furigana = new FuriganaService();
        Meanings = new Meanings();
        Overlay = new FuriganaOverlay(Furigana, Meanings, Configuration);
        Capture = new TextCapture(Furigana, Overlay);
        Nameplates = new NameplateFurigana(Furigana, Configuration);

        Theme.Init(PluginInterface.UiBuilder);
        ConfigWindow = new ConfigWindow(this);
        DebugWindow = new DebugWindow(this);
        DictionaryWindow = new DictionaryWindow(this);
        ShippedDictionaryWindow = new ShippedDictionaryWindow(this);
        KanjiListWindow = new KanjiListWindow(this);
        LearnWindow = new LearnWindow(this);
        ParticlesWindow = new LearnWindow(this, particles: true);
        RadicalsWindow = new RadicalsWindow(this);
        RadicalsGuide = new StudyGuideWindow(this, StudySubject.Radicals);
        KanjiGuide = new StudyGuideWindow(this, StudySubject.Kanji);
        WordsWindow = new WordsWindow(this);
        ChangelogWindow = new ChangelogWindow(this);

        WindowSystem.AddWindow(ConfigWindow);
        WindowSystem.AddWindow(DebugWindow);
        WindowSystem.AddWindow(DictionaryWindow);
        WindowSystem.AddWindow(ShippedDictionaryWindow);
        WindowSystem.AddWindow(KanjiListWindow);
        WindowSystem.AddWindow(LearnWindow);
        WindowSystem.AddWindow(ParticlesWindow);
        WindowSystem.AddWindow(RadicalsWindow);
        WindowSystem.AddWindow(RadicalsGuide);
        WindowSystem.AddWindow(KanjiGuide);
        WindowSystem.AddWindow(WordsWindow);
        WindowSystem.AddWindow(ChangelogWindow);

        // "What's new" after an update. A fresh install has nothing to catch up on.
        if (savedConfig == null)
        {
            Configuration.LastSeenChangelog = Changelog.Current.ToString();
            Configuration.Save();
        }
        else
        {
            ChangelogWindow.OpenNew(Version.TryParse(Configuration.LastSeenChangelog, out var seen) ? seen : null);
        }

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open the furigana settings. /furigana kana opens the kana charts, /furigana vocabulary the vocabulary, /furigana particles the particles, /furigana radicals the radicals, /furigana kanji the Kanji List, /furigana news what's new, /furigana debug the Debug Menu."
        });

        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;
        PluginInterface.UiBuilder.Draw += Overlay.Draw;
        PluginInterface.UiBuilder.Draw += BigKanji.Draw;
        PluginInterface.UiBuilder.Draw += PartTextures.Draw;

        // Both buttons in the plugin installer open the settings window.
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += ToggleConfigUi;

        Log.Information($"===Loaded {PluginInterface.Manifest.Name}===");
    }

    // KamiToolKit (native windows) needs an async start and stop.
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await KamiToolKitLibrary.InitializeAsync(PluginInterface, "Furigana Reader");

        KanjiList = new KanjiListAddon(this)
        {
            InternalName = KanjiListAddon.AddonName,
            Title = "KANJI LIST",
        };
    }

    public async ValueTask DisposeAsync()
    {
        if (KanjiList != null)
            await KanjiList.DisposeAsync();
        await KamiToolKitLibrary.DisposeAsync();

        Dispose();
    }

    private void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.Draw -= Overlay.Draw;
        PluginInterface.UiBuilder.Draw -= BigKanji.Draw;
        PluginInterface.UiBuilder.Draw -= PartTextures.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleConfigUi;

        WindowSystem.RemoveAllWindows();

        ConfigWindow.Dispose();
        Theme.Dispose();
        DebugWindow.Dispose();
        DictionaryWindow.Dispose();
        BigKanji.Dispose();
        PartTextures.Dispose();
        KanjiListWindow.Dispose();
        LearnWindow.Dispose();
        ParticlesWindow.Dispose();
        RadicalsWindow.Dispose();
        RadicalsGuide.Dispose();
        KanjiGuide.Dispose();
        WordsWindow.Dispose();
        ChangelogWindow.Dispose();

        Capture.Dispose();
        Nameplates.Dispose();
        Overlay.Dispose();
        Furigana.Dispose();

        CommandManager.RemoveHandler(CommandName);
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "debug":
                DebugWindow.Toggle();
                break;
            case "kanji":
                ToggleKanjiListUi();
                break;
            case "learn":
            case "kana":
                LearnWindow.Toggle();
                break;
            case "particles":
                ParticlesWindow.Toggle();
                break;
            case "radicals":
            case "parts":
                RadicalsWindow.Toggle();
                break;
            case "words":
            case "vocabulary":
            case "vocab":
                WordsWindow.Toggle();
                break;
            case "news":
            case "changelog":
                ShowChangelog();
                break;
            default:
                ConfigWindow.Toggle();
                break;
        }
    }

    // The plugin used to be called SamplePlugin, and Dalamud keeps saved data under the plugin's name.
    // On first load under the new name, copy the old settings and the user's dictionary across.
    // Nothing is copied over data that already exists, and the old files are left in place.
    private static void MigrateFromSamplePlugin()
    {
        const string oldName = "SamplePlugin";

        try
        {
            var newDir = PluginInterface.GetPluginConfigDirectory();
            var configsRoot = Path.GetDirectoryName(newDir);
            if (configsRoot == null) return;

            var oldJson = Path.Combine(configsRoot, oldName + ".json");
            var newJson = Path.Combine(configsRoot, PluginInterface.InternalName + ".json");
            if (File.Exists(oldJson) && !File.Exists(newJson))
            {
                // The saved file names the settings class with its old namespace and assembly.
                var json = File.ReadAllText(oldJson).Replace(oldName, PluginInterface.InternalName);
                File.WriteAllText(newJson, json);
                Log.Information("[Furigana] copied settings from SamplePlugin");
            }

            var oldDir = Path.Combine(configsRoot, oldName);
            if (Directory.Exists(oldDir))
            {
                Directory.CreateDirectory(newDir);
                foreach (var oldFile in Directory.GetFiles(oldDir))
                {
                    var newFile = Path.Combine(newDir, Path.GetFileName(oldFile));
                    if (File.Exists(newFile)) continue;

                    File.Copy(oldFile, newFile);
                    Log.Information("[Furigana] copied {File} from SamplePlugin", Path.GetFileName(oldFile));
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Furigana] could not copy saved data from SamplePlugin");
        }
    }

    public void ToggleConfigUi() => ConfigWindow.Toggle();
    public void ToggleDebugUi() => DebugWindow.Toggle();
    public void ToggleDictionaryUi() => DictionaryWindow.Toggle();
    public void ToggleShippedDictionaryUi() => ShippedDictionaryWindow.Toggle();
    public void ToggleLearnUi() => LearnWindow.Toggle();
    public void ToggleParticlesUi() => ParticlesWindow.Toggle();
    public void ToggleRadicalsUi() => RadicalsWindow.Toggle();

    /// <summary>Opens or closes a study guideline (from the Radicals window or the Kanji List).</summary>
    public void ToggleStudyGuide(StudySubject subject)
    {
        var window = subject == StudySubject.Kanji ? KanjiGuide : RadicalsGuide;
        window.Toggle();
        if (window.IsOpen) window.BringToFront();
    }
    public void ToggleWordsUi() => WordsWindow.Toggle();
    public void ShowChangelog() => ChangelogWindow.OpenAll();

    // Opens the Kanji List in the chosen style, closing the other one. Native windows must be opened
    // and closed on the game's main thread.
    public void ToggleKanjiListUi()
    {
        if (Configuration.KanjiListStyle == 1)
        {
            KanjiListWindow.IsOpen = false;
            Framework.RunOnFrameworkThread(() => KanjiList?.Toggle());
        }
        else
        {
            Framework.RunOnFrameworkThread(() => { if (KanjiList?.IsOpen == true) KanjiList.Close(); });
            KanjiListWindow.Toggle();
        }
    }

    /// <summary>Opens the Kanji List, in the chosen style, on one kanji: its level, with its panel open.</summary>
    public void ShowKanji(char kanji)
    {
        if (Kanji.Find(kanji) is not { } info) return;
        if (Configuration.KanjiListStyle == 1)
        {
            KanjiListWindow.IsOpen = false;
            Framework.RunOnFrameworkThread(() => KanjiList?.ShowKanji(info));
        }
        else
        {
            Framework.RunOnFrameworkThread(() => { if (KanjiList?.IsOpen == true) KanjiList.Close(); });
            KanjiListWindow.Show(info);
        }
    }
}
