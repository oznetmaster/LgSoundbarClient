// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// Protocol references and third-party notices: see ATTRIBUTIONS.md and THIRD-PARTY-NOTICES.txt.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LgSoundbar.Client;

public sealed partial class SoundbarClient
	{
	private const string SettingsView = "SETTING_VIEW_INFO";
	private const string EqualizerView = "EQ_VIEW_INFO";
	private static readonly Dictionary<SoundbarAudioOption, string[]> OptionFields = new ()
		{
		[SoundbarAudioOption.NightMode] = new[] { "b_night_time", "b_night_mode" },
		[SoundbarAudioOption.DynamicRangeControl] = new[] { "b_drc" },
		[SoundbarAudioOption.AutoVolume] = new[] { "b_auto_vol" },
		[SoundbarAudioOption.NeuralX] = new[] { "b_neuralx" },
		[SoundbarAudioOption.DialogEnhancement] = new[] { "b_enable_dialog" }
		};

	/// <summary>Reads supported channel levels, audio options and audio delay.</summary>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public async Task<SoundbarAudioSettings> ReadAudioSettingsAsync (CancellationToken token)
		 => ReadAudioSettings (await ReadViewAsync (SettingsView, token).ConfigureAwait (false));

	/// <summary>Sets and confirms a reported channel level within its advertised range.</summary>
	/// <param name="channel">The model-reported channel name.</param>
	/// <param name="level">The requested channel or tone level.</param>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public async Task<SoundbarChannelLevel> SetChannelLevelAsync (string channel, int level, CancellationToken token)
		{
		if (string.IsNullOrWhiteSpace (channel))
			throw new ArgumentException ("Enter a reported channel name.", nameof (channel));
		var baseline = await ReadViewAsync (SettingsView, token).ConfigureAwait (false);
		if (!ReadChannels (baseline).TryGetValue (channel, out var range))
			throw new NotSupportedException ($"The soundbar does not report channel '{channel}'.");
		if (level < range.Minimum || level > range.Maximum)
			throw new ArgumentOutOfRangeException (nameof (level));
		var result = await WriteSettingAsync (SettingsView, $"i_{channel}_level", new SettingValue (level - range.Minimum), baseline, token).ConfigureAwait (false);
		return ReadChannels (result)[channel];
		}

	/// <summary>Sets and confirms an advertised boolean audio option.</summary>
	/// <param name="option">The advertised audio option to change.</param>
	/// <param name="enabled">The requested option state.</param>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public async Task<SoundbarAudioSettings> SetAudioOptionAsync (SoundbarAudioOption option, bool enabled, CancellationToken token)
		{
		if (!OptionFields.TryGetValue (option, out var fields))
			throw new ArgumentOutOfRangeException (nameof (option));
		var baseline = await ReadViewAsync (SettingsView, token).ConfigureAwait (false);
		string? field = fields.FirstOrDefault (name => baseline.TryGetValue (name, out var value) && value.Boolean.HasValue);
		if (field is null)
			throw new NotSupportedException ($"The soundbar does not report {option}.");
		return ReadAudioSettings (await WriteSettingAsync (SettingsView, field, new SettingValue (enabled), baseline, token).ConfigureAwait (false));
		}

	/// <summary>Sets and confirms the audio delay in milliseconds.</summary>
	/// <param name="milliseconds">Audio delay in milliseconds.</param>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public async Task<SoundbarAudioSettings> SetAudioDelayAsync (int milliseconds, CancellationToken token)
		{
		if (milliseconds < 0)
			throw new ArgumentOutOfRangeException (nameof (milliseconds));
		var baseline = await ReadViewAsync (SettingsView, token).ConfigureAwait (false);
		return ReadAudioSettings (await WriteSettingAsync (SettingsView, "i_av_sync", new SettingValue (milliseconds), baseline, token).ConfigureAwait (false));
		}

	/// <summary>Reads the advertised equalizer presets and tone levels.</summary>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public async Task<SoundbarEqualizer> ReadEqualizerAsync (CancellationToken token)
		 => ReadEqualizer (await ReadViewAsync (EqualizerView, token).ConfigureAwait (false));

	/// <summary>Selects and confirms an advertised equalizer preset.</summary>
	/// <param name="preset">The advertised equalizer preset code.</param>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public async Task<SoundbarEqualizer> SetEqualizerPresetAsync (int preset, CancellationToken token)
		{
		if (preset < 0)
			throw new ArgumentOutOfRangeException (nameof (preset));
		var baseline = await ReadViewAsync (EqualizerView, token).ConfigureAwait (false);
		var equalizer = ReadEqualizer (baseline);
		if (equalizer.AvailablePresets.Count > 0 && !equalizer.AvailablePresets.Contains (preset))
			throw new ArgumentOutOfRangeException (nameof (preset), "Select a preset reported by the soundbar.");
		return ReadEqualizer (await WriteSettingAsync (EqualizerView, "i_curr_eq", new SettingValue (preset), baseline, token).ConfigureAwait (false));
		}

	/// <summary>Sets and confirms the supported bass or treble level.</summary>
	/// <param name="tone">The tone to adjust.</param>
	/// <param name="level">The requested channel or tone level.</param>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public async Task<SoundbarEqualizer> SetToneLevelAsync (SoundbarTone tone, int level, CancellationToken token)
		{
		string field = tone switch
			{
				SoundbarTone.Bass => "i_bass",
				SoundbarTone.Treble => "i_treble",
				_ => throw new ArgumentOutOfRangeException (nameof (tone))
				};
		var baseline = await ReadViewAsync (EqualizerView, token).ConfigureAwait (false);
		return ReadEqualizer (await WriteSettingAsync (EqualizerView, field, new SettingValue (level), baseline, token).ConfigureAwait (false));
		}

	private Task<Dictionary<string, SettingValue>> ReadViewAsync (string view, CancellationToken token)
		 => ExchangeAsync (new Message<Dictionary<string, SettingValue>> { Command = "get", Name = view }, token);

	private async Task<Dictionary<string, SettingValue>> WriteSettingAsync (string view, string field, SettingValue value,
		Dictionary<string, SettingValue> baseline, CancellationToken token)
		{
		if (!baseline.TryGetValue (field, out var previous) || !previous.SameKind (value))
			throw new NotSupportedException ($"The soundbar does not report '{field}'.");
		if (previous.Equals (value))
			return baseline;
		await ExchangeAsync (new Message<Dictionary<string, SettingValue>>
			{
			Command = "set",
			Name = view,
			Payload = new () { [field] = value }
			}, token).ConfigureAwait (false);
		for (int attempt = 0; attempt < 8; attempt++)
			{
			var current = await ReadViewAsync (view, token).ConfigureAwait (false);
			if (current.TryGetValue (field, out var observed) && observed.Equals (value))
				return current;
			await Task.Delay (250, token).ConfigureAwait (false);
			}
		throw new IOException ($"The soundbar did not confirm '{field}'.");
		}

	private static SoundbarAudioSettings ReadAudioSettings (Dictionary<string, SettingValue> values)
		{
		var options = new Dictionary<SoundbarAudioOption, bool> ();
		foreach (var option in OptionFields)
			{
			foreach (string field in option.Value)
				if (values.TryGetValue (field, out var item) && item.Boolean is bool enabled)
					{
					options.Add (option.Key, enabled);
					break;
					}
			}
		return new SoundbarAudioSettings (ReadChannels (values), options, GetInt (values, "i_av_sync"));
		}

	private static Dictionary<string, SoundbarChannelLevel> ReadChannels (Dictionary<string, SettingValue> values)
		{
		var channels = new Dictionary<string, SoundbarChannelLevel> (StringComparer.Ordinal);
		foreach (string field in values.Keys)
			{
			if (field.Length <= 8 || !field.StartsWith ("i_", StringComparison.Ordinal) || !field.EndsWith ("_level", StringComparison.Ordinal))
				continue;
			string channel = field.Substring (2, field.Length - 8);
			if (GetInt (values, field) is int encoded && GetInt (values, $"i_{channel}_min") is int min &&
				GetInt (values, $"i_{channel}_max") is int max && encoded >= 0 && encoded <= (long)max - min)
				channels.Add (channel, new SoundbarChannelLevel (min + encoded, min, max));
			}
		return channels;
		}

	private static SoundbarEqualizer ReadEqualizer (Dictionary<string, SettingValue> values)
		{
		var presets = values.TryGetValue ("ai_eq_list", out var list) ? list.Integers ?? [] : [];
		return new SoundbarEqualizer (GetInt (values, "i_curr_eq"), presets, GetInt (values, "i_bass"), GetInt (values, "i_treble"));
		}

	private static int? GetInt (Dictionary<string, SettingValue> values, string name)
		 => values.TryGetValue (name, out var value) ? value.Integer : null;
	}

/// <summary>Model-dependent audio processing options.</summary>
public enum SoundbarAudioOption
	{
	/// <summary>Reduced dynamic range for night listening.</summary>
	NightMode,
	/// <summary>Dynamic range compression.</summary>
	DynamicRangeControl,
	/// <summary>Automatic volume leveling.</summary>
	AutoVolume,
	/// <summary>DTS Neural:X audio processing.</summary>
	NeuralX,
	/// <summary>Dialog enhancement.</summary>
	DialogEnhancement
	}
/// <summary>Supported tone controls.</summary>
public enum SoundbarTone
	{
	/// <summary>Bass tone adjustment.</summary>
	Bass,
	/// <summary>Treble tone adjustment.</summary>
	Treble
	}

/// <summary>Reported model-specific channel and audio settings.</summary>
public sealed class SoundbarAudioSettings
	{
	internal SoundbarAudioSettings (Dictionary<string, SoundbarChannelLevel> channels,
		Dictionary<SoundbarAudioOption, bool> options, int? delay)
		{
		Channels = new ReadOnlyDictionary<string, SoundbarChannelLevel> (channels);
		Options = new ReadOnlyDictionary<SoundbarAudioOption, bool> (options);
		AudioDelayMilliseconds = delay;
		}
	/// <summary>Channels and their supported adjustment ranges.</summary>
	/// <value>Channels and their supported adjustment ranges.</value>
	public IReadOnlyDictionary<string, SoundbarChannelLevel> Channels
		{
		get;
		}
	/// <summary>Boolean audio options supported by the device.</summary>
	/// <value>Boolean audio options supported by the device.</value>
	public IReadOnlyDictionary<SoundbarAudioOption, bool> Options
		{
		get;
		}
	/// <summary>Audio delay in milliseconds, if advertised.</summary>
	/// <value>Audio delay in milliseconds, if advertised.</value>
	public int? AudioDelayMilliseconds
		{
		get;
		}
	}

/// <summary>A confirmed channel level and its adjustment range.</summary>
public sealed class SoundbarChannelLevel
	{
	internal SoundbarChannelLevel (int level, int minimum, int maximum)
		{
		Level = level;
		Minimum = minimum;
		Maximum = maximum;
		}
	/// <summary>The current signed channel level.</summary>
	/// <value>The current signed channel level.</value>
	public int Level
		{
		get;
		}
	/// <summary>The minimum supported channel level.</summary>
	/// <value>The minimum supported channel level.</value>
	public int Minimum
		{
		get;
		}
	/// <summary>The maximum supported channel level.</summary>
	/// <value>The maximum supported channel level.</value>
	public int Maximum
		{
		get;
		}
	}

/// <summary>Reported equalizer preset and tone settings.</summary>
public sealed class SoundbarEqualizer
	{
	internal SoundbarEqualizer (int? preset, int[] availablePresets, int? bass, int? treble)
		{
		Preset = preset;
		AvailablePresets = Array.AsReadOnly (availablePresets);
		Bass = bass;
		Treble = treble;
		}
	/// <summary>The current preset, if advertised.</summary>
	/// <value>The current preset, if advertised.</value>
	public int? Preset
		{
		get;
		}
	/// <summary>Preset codes advertised by the device.</summary>
	/// <value>Preset codes advertised by the device.</value>
	public IReadOnlyList<int> AvailablePresets
		{
		get;
		}
	/// <summary>The bass level, if advertised.</summary>
	/// <value>The bass level, if advertised.</value>
	public int? Bass
		{
		get;
		}
	/// <summary>The treble level, if advertised.</summary>
	/// <value>The treble level, if advertised.</value>
	public int? Treble
		{
		get;
		}
	}