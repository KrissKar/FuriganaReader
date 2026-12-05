using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using SamplePlugin.Windows;

namespace SamplePlugin;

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

    private const string CommandName = "/furigana";

    public Configuration Configuration { get; init; }

    public FuriganaService Furigana { get; }
    public HoverPopup Hover { get; }
    public InlineFurigana Inline { get; }
    public TextCapture Capture { get; }

    public readonly WindowSystem WindowSystem = new("SamplePlugin");
    private ConfigWindow ConfigWindow { get; init; }
    private MainWindow DebugWindow { get; init; }
    private DictionaryWindow DictionaryWindow { get; init; }

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        // Loads the override files and starts loading the dictionary in the background.
        Furigana = new FuriganaService();
        Hover = new HoverPopup(Furigana, Configuration);
        Inline = new InlineFurigana(Furigana, Configuration);
        Capture = new TextCapture(Furigana, Hover, Inline);

        ConfigWindow = new ConfigWindow(this);
        DebugWindow = new MainWindow(this);
        DictionaryWindow = new DictionaryWindow(this);

        WindowSystem.AddWindow(ConfigWindow);
        WindowSystem.AddWindow(DebugWindow);
        WindowSystem.AddWindow(DictionaryWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open the furigana settings"
        });

        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;
        PluginInterface.UiBuilder.Draw += Hover.Draw;
        PluginInterface.UiBuilder.Draw += Inline.Draw;

        // Both buttons in the plugin installer open the settings window.
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += ToggleConfigUi;

        Log.Information($"===Loaded {PluginInterface.Manifest.Name}===");
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.Draw -= Hover.Draw;
        PluginInterface.UiBuilder.Draw -= Inline.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleConfigUi;

        WindowSystem.RemoveAllWindows();

        ConfigWindow.Dispose();
        DebugWindow.Dispose();
        DictionaryWindow.Dispose();

        Capture.Dispose();
        Inline.Dispose();
        Furigana.Dispose();

        CommandManager.RemoveHandler(CommandName);
    }

    private void OnCommand(string command, string args)
    {
        ConfigWindow.Toggle();
    }

    public void ToggleConfigUi() => ConfigWindow.Toggle();
    public void ToggleDebugUi() => DebugWindow.Toggle();
    public void ToggleDictionaryUi() => DictionaryWindow.Toggle();
}
