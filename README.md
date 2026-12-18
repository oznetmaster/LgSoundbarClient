# LgSoundbarClient

Independent LG soundbar local network control for .NET 10 and .NET Framework 4.7.2.

Install the [NuGet package](https://www.nuget.org/packages/LgSoundbarClient).

```csharp
using LgSoundbar.Client;

var soundbar = new SoundbarClient("soundbar.example.net");
SoundbarDeviceInfo device = await soundbar.ReadDeviceInfoAsync(cancellationToken);
SoundbarInputs inputs = await soundbar.ReadInputsAsync(cancellationToken);
SoundbarState state = await soundbar.ReadStateAsync(cancellationToken);
state = await soundbar.SetMuteAsync(state, true, cancellationToken);
```

Create one client per soundbar address. The client uses its local speaker protocol over TCP port 9741. The soundbar must be reachable for network commands. Power and standby support varies by model and connection.

SetInputAsync takes a device-reported input code and checks the changed input, with optional equivalent codes for models reporting grouped Optical/ARC modes. SetVolumeAsync uses the device's reported maximum volume.

ReadAudioSettingsAsync reports available channel names, their ranges, processing options, and audio delay. SetChannelLevelAsync, SetAudioOptionAsync and SetAudioDelayAsync confirm the requested change. ReadEqualizerAsync, SetEqualizerPresetAsync and SetToneLevelAsync handle the available presets, bass, and treble.

See the [API documentation](https://oznetmaster.github.io/LgSoundbarClient/) and [attributions](ATTRIBUTIONS.md).
