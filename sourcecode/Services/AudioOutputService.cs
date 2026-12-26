using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AudioWavePlayer.Services;

public enum AudioOutputMode
{
    WasapiShared,
    WasapiExclusive,
    WaveOut
}

public sealed record AudioOutputDeviceOption(string Id, string DisplayName, int MaxChannels)
{
    public override string ToString() => DisplayName;
}

/// <summary>
/// Enumerates Windows WASAPI playback devices and constructs WASAPI Shared, WASAPI Exclusive,
/// or WaveOut players with clean automatic fallback if an exclusive endpoint rejects a format.
/// </summary>
public static class AudioOutputService
{
    public static List<AudioOutputDeviceOption> GetOutputDevices()
    {
        var result = new List<AudioOutputDeviceOption>
        {
            new("", "System Default", 2)
        };

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            foreach (var dev in devices)
            {
                try
                {
                    var ch = Math.Clamp(dev.AudioClient.MixFormat.Channels, 1, 8);
                    var suffix = ch > 2 ? $" ({ch} ch)" : "";
                    result.Add(new AudioOutputDeviceOption(dev.ID, $"{dev.FriendlyName}{suffix}", ch));
                }
                catch
                {
                    result.Add(new AudioOutputDeviceOption(dev.ID, dev.FriendlyName, 2));
                }
                finally
                {
                    dev.Dispose();
                }
            }
        }
        catch
        {
            // Keep System Default option if CoreAudio enumeration fails.
        }

        return result;
    }

    public static int GetEndpointChannelCount(string? deviceId, AudioOutputMode mode)
    {
        if (mode == AudioOutputMode.WaveOut)
        {
            return 2;
        }

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = ResolveDevice(enumerator, deviceId);
            if (device is not null)
            {
                return Math.Clamp(device.AudioClient.MixFormat.Channels, 2, 8);
            }
        }
        catch
        {
            // Fallback to stereo.
        }

        return 2;
    }

    public static IWavePlayer CreateAndInitOutput(
        IWaveProvider waveProvider,
        string? deviceId,
        AudioOutputMode mode,
        out string activeModeLabel)
    {
        if (mode is AudioOutputMode.WasapiShared or AudioOutputMode.WasapiExclusive)
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                var device = ResolveDevice(enumerator, deviceId);
                if (device is not null)
                {
                    if (mode == AudioOutputMode.WasapiExclusive)
                    {
                        try
                        {
                            var exclusiveOut = new WasapiOut(device, AudioClientShareMode.Exclusive, useEventSync: true, latency: 60);
                            exclusiveOut.Init(waveProvider);
                            activeModeLabel = $"WASAPI Exclusive · {device.FriendlyName}";
                            return exclusiveOut;
                        }
                        catch
                        {
                            // Fall through to WASAPI Shared if hardware/app blocks exclusive access.
                        }
                    }

                    var sharedOut = new WasapiOut(device, AudioClientShareMode.Shared, useEventSync: true, latency: 100);
                    sharedOut.Init(waveProvider);
                    activeModeLabel = $"WASAPI Shared · {device.FriendlyName}";
                    return sharedOut;
                }
            }
            catch
            {
                // Fall back to WaveOutEvent below.
            }
        }

        var waveOut = new WaveOutEvent
        {
            DesiredLatency = 150,
            NumberOfBuffers = 3
        };
        waveOut.Init(waveProvider);
        activeModeLabel = "WaveOut (Default)";
        return waveOut;
    }

    private static MMDevice? ResolveDevice(MMDeviceEnumerator enumerator, string? deviceId)
    {
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            try
            {
                var found = enumerator.GetDevice(deviceId);
                if (found.State == DeviceState.Active)
                {
                    return found;
                }

                found.Dispose();
            }
            catch
            {
                // Device unplugged; fall back to default.
            }
        }

        try
        {
            return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }
        catch
        {
            return null;
        }
    }
}
