using System;
using System.IO;
using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using FuriganaReader.Core;
using FuriganaReader.Overlay;
using FuriganaReader.Windows;

namespace FuriganaReader;

public sealed class Plugin : IDalamudPlugin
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
    public HoverPopup Hover { get; }
    public FuriganaOverlay Overlay { get; }
    public TextCapture Capture { get; }
    public NameplateFurigana Nameplates { get; }

    public readonly WindowSystem WindowSystem = new("FuriganaReader");
    private ConfigWindow ConfigWindow { get; init; }
    private DebugWindow DebugWindow { get; init; }
    private DictionaryWindow DictionaryWindow { get; init; }
    private KanjiListWindow KanjiListWindow { get; init; }

    /// <summary>The kanji the user has learned (see the Kanji List window).</summary>
    public static KnownKanji Known { get; private set; } = null!;

    /// <summary>The JLPT kanji lists, loaded the first time the Kanji List window opens.</summary>
    public KanjiData Kanji { get; } = new();
    private ShippedDictionaryWindow ShippedDictionaryWindow { get; init; }

    public Plugin()
    {
        MigrateFromSamplePlugin();
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        Known = new KnownKanji(Configuration);

        // Loads the override files and starts loading the dictionary in the background.
        Furigana = new FuriganaService();
        Hover = new HoverPopup(Furigana, Configuration);
        Meanings = new Meanings();
        Overlay = new FuriganaOverlay(Furigana, Meanings, Configuration);
        Capture = new TextCapture(Furigana, Hover, Overlay);
        Nameplates = new NameplateFurigana(Furigana, Configuration);

        ConfigWindow = new ConfigWindow(this);
        DebugWindow = new DebugWindow(this);
        DictionaryWindow = new DictionaryWindow(this);
        ShippedDictionaryWindow = new ShippedDictionaryWindow(this);
        KanjiListWindow = new KanjiListWindow(this);

        WindowSystem.AddWindow(ConfigWindow);
        WindowSystem.AddWindow(DebugWindow);
        WindowSystem.AddWindow(DictionaryWindow);
        WindowSystem.AddWindow(ShippedDictionaryWindow);
        WindowSystem.AddWindow(KanjiListWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open the furigana settings"
        });

        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;
        PluginInterface.UiBuilder.Draw += Hover.Draw;
        PluginInterface.UiBuilder.Draw += Overlay.Draw;

        // Both buttons in the plugin installer open the settings window.
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += ToggleConfigUi;

        Log.Information($"===Loaded {PluginInterface.Manifest.Name}===");
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.Draw -= Hover.Draw;
        PluginInterface.UiBuilder.Draw -= Overlay.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleConfigUi;

        WindowSystem.RemoveAllWindows();

        ConfigWindow.Dispose();
        DebugWindow.Dispose();
        DictionaryWindow.Dispose();
        KanjiListWindow.Dispose();

        Capture.Dispose();
        Nameplates.Dispose();
        Overlay.Dispose();
        Furigana.Dispose();

        CommandManager.RemoveHandler(CommandName);
    }

    private void OnCommand(string command, string args)
    {
        ConfigWindow.Toggle();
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
    public void ToggleKanjiListUi() => KanjiListWindow.Toggle();
}
