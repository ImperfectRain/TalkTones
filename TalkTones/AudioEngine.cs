using ManagedBass;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace TalkTones;

public sealed class AudioEngine : IDisposable
{
    private readonly Dictionary<string, string> soundPaths = new();
    private readonly List<int> activeStreams = new();
    private bool initialized;

    public void Initialize(string soundsDirectory)
    {
        if (initialized)
            return;

        var bassPath = Path.Combine(
            Plugin.PluginInterface.AssemblyLocation.Directory?.FullName!,
            "bass.dll"
        );

        NativeLibrary.Load(bassPath);

        if (!Bass.Init())
        {
            Plugin.Log.Error($"Bass.Init failed: {Bass.LastError}");
            return;
        }

        foreach (var file in Directory.GetFiles(
    soundsDirectory,
    "*.wav",
    SearchOption.AllDirectories))
        {
            var key = Path.GetRelativePath(soundsDirectory, file);
            key = Path.ChangeExtension(key, null)!.Replace('\\', '/');

            Plugin.Log.Information($"Loaded sound key: {key}");
            soundPaths[key] = file;
        }

        Plugin.Log.Information($"AudioEngine loaded {soundPaths.Count} sounds.");
        initialized = true;
    }

    public void Play(string key, float pitchVariance = 0.35f, float basePitch = 1.0f)
    {
        if (!initialized)
            return;

        if (!soundPaths.TryGetValue(key, out var path))
        {
            Plugin.Log.Warning($"Missing sound key: {key}");
            return;
        }

        CleanupFinishedStreams();

        var stream = Bass.CreateStream(path, 0, 0, BassFlags.Default);

        if (stream == 0)
        {
            Plugin.Log.Warning($"Failed to create stream for {key}. Error: {Bass.LastError}");
            return;
        }

        if (Bass.ChannelGetAttribute(stream, ChannelAttribute.Frequency, out float baseFrequency))
        {
            var pitchOffset = 1f + Random.Shared.NextSingle() * pitchVariance * 2f - pitchVariance;
            var newFrequency = baseFrequency * basePitch * pitchOffset;
            Bass.ChannelSetAttribute(stream, ChannelAttribute.Frequency, newFrequency);
        }

        var volume = 0.65f + Random.Shared.NextSingle() * 0.5f;
        Bass.ChannelSetAttribute(stream, ChannelAttribute.Volume, volume);

        activeStreams.Add(stream);
        Bass.ChannelPlay(stream);
    }

    private void CleanupFinishedStreams()
    {
        for (var i = activeStreams.Count - 1; i >= 0; i--)
        {
            var stream = activeStreams[i];

            if (Bass.ChannelIsActive(stream) == PlaybackState.Stopped)
            {
                Bass.StreamFree(stream);
                activeStreams.RemoveAt(i);
            }
        }
    }

    public void Dispose()
    {
        foreach (var stream in activeStreams)
            Bass.StreamFree(stream);

        activeStreams.Clear();
        Bass.Free();
    }
}
