using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using ManagedBass;
using TalkTones.Windows;
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;




namespace TalkTones;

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
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static ITargetManager TargetManager { get; private set; } = null!;

    private const string CommandName = "/talktones";

    private string lastDialogueText = string.Empty;

    private string overlayDialogueText = string.Empty;
    private int overlayVisibleCharacters = 0;
    private bool overlayActive = false;

    public Configuration Configuration { get; init; }

    public readonly WindowSystem WindowSystem = new("TalkTones");
    private ConfigWindow ConfigWindow { get; init; }
    private MainWindow MainWindow { get; init; }

    private DateTime lastDialogueTime = DateTime.MinValue;
    private CancellationTokenSource? speechCts;
    private readonly object soundLock = new();

    private readonly AudioEngine audioEngine = new();

    private enum VoiceType
    {
        Squeaky,
        Deep
    }

    private VoiceType currentVoice = VoiceType.Deep;

    private bool ShouldSuppressSpeech()
    {
        if (Configuration.SuppressDuringCutscenes &&
            Condition[ConditionFlag.WatchingCutscene])
            return true;

        if (Configuration.SuppressDuringCutscenes &&
            Condition[ConditionFlag.WatchingCutscene78])
            return true;

        if (Configuration.SuppressDuringCutscenes &&
            Condition[ConditionFlag.OccupiedInCutSceneEvent])
            return true;

        return false;
    }

    private void OnDialogueClose(AddonEvent type, AddonArgs args)
    {
        speechCts?.Cancel();
        speechCts = null;
        lastDialogueText = string.Empty;

        overlayActive = false;
        overlayDialogueText = string.Empty;
        overlayVisibleCharacters = 0;
    }

    private string? CleanDialogueText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return text;

        var cleaned = new string(text
            .Where(c =>
                !char.IsControl(c) &&
                c != '=' &&
                c != '�' &&
                c != '' &&
                c != '' &&
                c != '' &&
                c != '')
            .ToArray());

        while (cleaned.Contains("  "))
            cleaned = cleaned.Replace("  ", " ");

        return cleaned.Trim();
    }
    private unsafe void OnDialogueUpdate(AddonEvent type, AddonArgs args)
    {
        if (ShouldSuppressSpeech())
        {
            speechCts?.Cancel();
            speechCts = null;
            return;
        }

        var addon = args.Addon;

        if (addon.Address == nint.Zero)
            return;

        var addonPtr = (AtkUnitBase*)addon.Address;

        overlayPosition = new Vector2(
    addonPtr->X - 65,
    addonPtr->Y + 34
);

        overlaySize = new Vector2(820, 125);



        if (!addonPtr->IsVisible)
        {
            speechCts?.Cancel();
            speechCts = null;
            lastDialogueText = string.Empty;

            overlayActive = false;
            overlayDialogueText = string.Empty;
            overlayVisibleCharacters = 0;

            return;
        }

        var text = this.TryReadTextFromAddon(addonPtr);
        text = CleanDialogueText(text);

        if (string.IsNullOrWhiteSpace(text))
            return;

        var now = DateTime.UtcNow;

        if (text == this.lastDialogueText && now - this.lastDialogueTime < TimeSpan.FromSeconds(10))
            return;

        this.lastDialogueText = text;
        this.lastDialogueTime = now;

        overlayDialogueText = text;
        overlayVisibleCharacters = 0;
        overlayActive = true;

        SetVoiceFromCurrentTarget();

        Log.Information($"Dialogue changed: {text}");

        speechCts?.Cancel();
        speechCts = new CancellationTokenSource();

     

        StartSpeechBlips(text, speechCts.Token);
    }

    private void StartSpeechBlips(string text, CancellationToken token)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                for (int i = 0; i < text.Length; i++)
                {
                    token.ThrowIfCancellationRequested();

                    char c = text[i];

                    overlayVisibleCharacters = i + 1;

                    if (char.IsLetter(c))
                    {
                        PlayBlip(c);
                    }

                    int delay = 26;

                    if (c == '.' || c == '!' || c == '?')
                        delay = 220;
                    else if (c == ',' || c == ';' || c == ':')
                        delay = 110;

                    await Task.Delay(delay, token);
                }
            }
            catch (TaskCanceledException)
            {
            }
        }, token);
    }

    private unsafe string? TryReadTextFromAddon(AtkUnitBase* addon)
    {
        if (addon->UldManager.NodeList == null)
            return null;

        string? bestText = null;

        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];

            if (node == null)
                continue;

           
            

            if ((NodeType)node->Type != NodeType.Text)
                continue;

            var textNode = (AtkTextNode*)node;

            if (i == 19)
            {
                node->ToggleVisibility(false);
            }

            var text = textNode->NodeText.ToString();

            if (i == 19 && overlayActive)
            {
                textNode->ToggleVisibility(false);
            }



            if (!string.IsNullOrWhiteSpace(text))
                bestText ??= text;
        }

        return bestText;
    }

    private void SetVoiceFromCurrentTarget()
    {
        var target = TargetManager.Target;

        if (target == null)
            return;

        // This is a rough first pass.
        // need to inspect what type/properties target exposes.
        Log.Information(
     $"Target: {target.Name}, Type: {target.ObjectKind}, " +
     $"DataId: {target.BaseId}, EntityId: {target.EntityId}, " +
     $"GameObjectId: {target.GameObjectId}"
 );

        SetVoiceFromNpcData(target.BaseId);
        
    }

    private void SetVoiceFromNpcData(uint npcId)
    {
        try
        {
            var baseSheet = DataManager.GetExcelSheet<ENpcBase>();
            var baseRow = baseSheet.GetRow(npcId);

            currentVoice = baseRow.Gender switch
            {
                1 => VoiceType.Squeaky,
                _ => VoiceType.Deep
            };

            Log.Information($"NPC {npcId} gender={baseRow.Gender}, voice={currentVoice}");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, $"Could not determine NPC gender for npcId {npcId}");

            currentVoice = VoiceType.Deep;
        }
    }

    private string? GetBlipFileForCharacter(char c)
    {
        c = char.ToLowerInvariant(c);

        if (c < 'a' || c > 'z')
            return null;

        var folder = currentVoice switch
        {
            VoiceType.Deep => "Deep",
            _ => "Squeaky"
        };

        return $"{folder}/snd_{c}.wav";
    }
    private void PlayBlip(char currentCharacter)
    {
        var file = GetBlipFileForCharacter(currentCharacter);

        if (file == null)
            return;

        var key = Path.ChangeExtension(file, null)!.Replace('\\', '/');

        var lower = char.ToLowerInvariant(currentCharacter);

        var variance = "aeiou".Contains(lower)
            ? 0.35f
            : 0.60f;

        var basePitch = GetBasePitchForCharacter(lower);

        audioEngine.Play(key, variance, basePitch);
    }

    private float GetBasePitchForCharacter(char c)
    {
        return c switch
        {
            'a' => 0.95f,
            'e' => 1.10f,
            'i' => 1.25f,
            'o' => 0.85f,
            'u' => 0.75f,

            's' or 'z' or 'x' => 1.35f,
            'm' or 'n' => 0.80f,
            'b' or 'd' or 'g' or 'p' or 't' or 'k' => 1.15f,

            _ => 1.00f
        };
    }

    private Vector2 overlayPosition = new(420, 820);
    private Vector2 overlaySize = new(810, 130);
    private void DrawDialogueOverlay()
    {
        if (!overlayActive)
            return;

        if (string.IsNullOrWhiteSpace(overlayDialogueText))
            return;

        var visibleCount = Math.Clamp(
            overlayVisibleCharacters,
            0,
            overlayDialogueText.Length
        );

        var visibleText = overlayDialogueText[..visibleCount];

        ImGui.SetNextWindowBgAlpha(0f);
        ImGui.SetNextWindowPos(overlayPosition);
        ImGui.SetNextWindowSize(overlaySize);

        ImGui.Begin(
            "TalkTones Dialogue Overlay",
            ImGuiWindowFlags.NoDecoration |
            ImGuiWindowFlags.NoInputs |
            ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoSavedSettings
        );

        var textColor = new Vector4(0.22f, 0.18f, 0.14f, 1.0f);

        ImGui.SetWindowFontScale(1.32f);
        ImGui.SetCursorPos(new Vector2(4, 0));

        ImGui.PushStyleColor(ImGuiCol.Text, textColor);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + overlaySize.X - 34f);

        ImGui.TextUnformatted(visibleText);

        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();

        ImGui.SetWindowFontScale(1.0f);

        ImGui.End();
    }
    public Plugin()
        
    {
        AddonLifecycle.RegisterListener(
    AddonEvent.PreFinalize,
    ["Talk", "BattleTalk"],
    this.OnDialogueClose);
        AddonLifecycle.RegisterListener(
    AddonEvent.PostUpdate,
    ["Talk", "BattleTalk"],
    this.OnDialogueUpdate);

        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        // You might normally want to embed resources and load them from the manifest stream
        var goatImagePath = System.IO.Path.Combine(PluginInterface.AssemblyLocation.Directory?.FullName!, "goat.png");

        var soundsPath = System.IO.Path.Combine(
     PluginInterface.AssemblyLocation.Directory?.FullName!,
     "Sounds"
 );

        try
        {
           
        }
        catch (Exception ex)
        {
            Log.Error(ex, "AudioEngine failed to initialize.");
        }


       audioEngine.Initialize(soundsPath);


        ConfigWindow = new ConfigWindow(this);
        MainWindow = new MainWindow(this, goatImagePath);

        WindowSystem.AddWindow(ConfigWindow);
        WindowSystem.AddWindow(MainWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "A useful message to display in /xlhelp"
        });

        // Tell the UI system that we want our windows to be drawn through the window system
        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;

        PluginInterface.UiBuilder.Draw += DrawDialogueOverlay;

        // This adds a button to the plugin installer entry of this plugin which allows
        // toggling the display status of the configuration ui
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;

        // Adds another button doing the same but for the main ui of the plugin
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;

        // Add a simple message to the log with level set to information
        // Use /xllog to open the log window in-game
        // Example Output: 00:57:54.959 | INF | [TalkTones] ===A cool log message from Sample Plugin===
        Log.Information($"===TALKTONES Test Build===");
    }

    public void Dispose()
    {
        // Unregister all actions to not leak anything during disposal of plugin
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.Draw -= DrawDialogueOverlay;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        
        WindowSystem.RemoveAllWindows();

        ConfigWindow.Dispose();
        MainWindow.Dispose();

        CommandManager.RemoveHandler(CommandName);

        audioEngine.Dispose();

        AddonLifecycle.UnregisterListener(
    AddonEvent.PostUpdate,
    ["Talk", "BattleTalk"],
    this.OnDialogueUpdate);
        AddonLifecycle.UnregisterListener(
        AddonEvent.PreFinalize,
        ["Talk", "BattleTalk"],
        this.OnDialogueClose);
    }

    private void OnCommand(string command, string args)
    {
        // In response to the slash command, toggle the display status of our main ui
        MainWindow.Toggle();
    }
    
    public void ToggleConfigUi() => ConfigWindow.Toggle();
    public void ToggleMainUi() => MainWindow.Toggle();
}
