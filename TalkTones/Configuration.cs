using Dalamud.Configuration;
using System;

namespace TalkTones;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;

    public bool IsConfigWindowMovable { get; set; } = true;
    public bool SomePropertyToBeSavedAndWithADefault { get; set; } = true;
    public bool Enabled { get; set; } = true;
    public bool SuppressDuringCutscenes { get; set; } = true;
    public float Volume { get; set; } = 0.5f;



    // The below exists just to make saving less cumbersome
    public void Save()
    {
        Plugin.PluginInterface.SavePluginConfig(this);
    }
}
