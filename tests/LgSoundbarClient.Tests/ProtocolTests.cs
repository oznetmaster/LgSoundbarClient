// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using LgSoundbar.Client;

using NUnit.Framework;

namespace LgSoundbarClient.Tests;

[TestFixture]
public sealed class ProtocolTests
	{
	[Test]
	public async Task DeviceFeedbackAndAudioSettingsRoundTrip ()
		{
		var listener = new TcpListener (IPAddress.Loopback, 0);
		listener.Start ();
		using var cancellation = new CancellationTokenSource (TimeSpan.FromSeconds (30));
		using var stop = cancellation.Token.Register (listener.Stop);
		var token = cancellation.Token;
		int port = ((IPEndPoint)listener.LocalEndpoint).Port;
		var client = new SoundbarClient (IPAddress.Loopback.ToString (), port);
		var server = ServeAsync (listener, token);
		try
			{
			Assert.That ((await client.ReadDeviceInfoAsync (token)).Model, Is.EqualTo ("Synthetic"));
			var state = await client.ReadStateAsync (token);
			Assert.That (state.Volume, Is.EqualTo (12));
			Assert.That (state.Maximum, Is.EqualTo (40));
			Assert.That (state.Muted, Is.False);
			Assert.That ((await client.SetVolumeAsync (state, 13, token)).Volume, Is.EqualTo (13));
			state = await client.ReadStateAsync (token);
			Assert.That ((await client.SetMuteAsync (state, true, token)).Muted, Is.True);
			Assert.That ((await client.ReadInputsAsync (token)).Available, Is.EqualTo (new[] { 1, 4 }));
			Assert.That (await client.SetInputAsync (4, token), Is.EqualTo (4));
			var audio = await client.ReadAudioSettingsAsync (token);
			Assert.That (audio.Channels["rear"].Level, Is.EqualTo (-2));
			Assert.That (audio.Options[SoundbarAudioOption.NightMode], Is.False);
			Assert.That (audio.Options.ContainsKey (SoundbarAudioOption.NeuralX), Is.False);
			Assert.That ((await client.SetChannelLevelAsync ("rear", 2, token)).Level, Is.EqualTo (2));
			Assert.That ((await client.SetAudioOptionAsync (SoundbarAudioOption.NightMode, true, token)).Options[SoundbarAudioOption.NightMode], Is.True);
			Assert.That ((await client.SetAudioDelayAsync (20, token)).AudioDelayMilliseconds, Is.EqualTo (20));
			var equalizer = await client.ReadEqualizerAsync (token);
			Assert.That (equalizer.AvailablePresets, Is.EqualTo (new[] { 1, 3 }));
			Assert.That (equalizer.Treble, Is.Null);
			Assert.That ((await client.SetEqualizerPresetAsync (3, token)).Preset, Is.EqualTo (3));
			Assert.That ((await client.SetToneLevelAsync (SoundbarTone.Bass, 2, token)).Bass, Is.EqualTo (2));
			_ = Assert.ThrowsAsync<NotSupportedException> (async () => await client.SetToneLevelAsync (SoundbarTone.Treble, 2, token));
			}
		finally
			{
			cancellation.Cancel ();
			listener.Stop ();
			try
				{
				await server;
				}
			catch (Exception error) when (token.IsCancellationRequested && error is SocketException or ObjectDisposedException or OperationCanceledException) { }
			}
		}

	private static async Task ServeAsync (TcpListener listener, CancellationToken token)
		{
		// The fixed values are part of the documented interoperability protocol.
		using var aes = Aes.Create ();
		aes.Key = Encoding.ASCII.GetBytes ("T^&*J%^7tr~4^%^&I(o%^!jIJ__+a0 k");
		aes.IV = Encoding.ASCII.GetBytes ("'%^Ur7gy$~t+f)%@");
		var records = new Dictionary<string, Dictionary<string, object>>
			{
			["PRODUCT_INFO"] = new () { ["s_model_name"] = "Synthetic" },
			["SPK_LIST_VIEW_INFO"] = new () { ["i_vol"] = 12, ["i_vol_max"] = 40, ["b_mute"] = false },
			["FUNC_VIEW_INFO"] = new () { ["i_curr_func"] = 1, ["ai_func_list"] = new[] { 1, 4 } },
			["SETTING_VIEW_INFO"] = new () { ["i_rear_level"] = 3, ["i_rear_min"] = -5, ["i_rear_max"] = 5, ["b_night_time"] = false, ["i_av_sync"] = 0, ["s_unrelated"] = "ignored" },
			["EQ_VIEW_INFO"] = new () { ["i_curr_eq"] = 1, ["ai_eq_list"] = new[] { 1, 3 }, ["i_bass"] = 0 }
			};
		while (!token.IsCancellationRequested)
			{
			using var peer = await listener.AcceptTcpClientAsync ();
			using var stream = peer.GetStream ();
			byte[] header = await ReadAsync (stream, 5, token);
			Assert.That (header[0], Is.EqualTo (0x10));
			int size = header[1] << 24 | header[2] << 16 | header[3] << 8 | header[4];
			byte[] packet = await ReadAsync (stream, size, token);
			using var decrypt = aes.CreateDecryptor ();
			using var request = JsonDocument.Parse (decrypt.TransformFinalBlock (packet, 0, packet.Length));
			string name = request.RootElement.GetProperty ("msg").GetString ()!;
			string command = request.RootElement.GetProperty ("cmd").GetString ()!;
			var record = records[name];
			if (command == "set")
				foreach (var field in request.RootElement.GetProperty ("data").EnumerateObject ())
					{
					Assert.That (record.ContainsKey (field.Name), Is.True);
					record[field.Name] = field.Value.ValueKind == JsonValueKind.Number ? field.Value.GetInt32 () : field.Value.GetBoolean ();
					}
			byte[] plain = JsonSerializer.SerializeToUtf8Bytes (new
				{
				cmd = "notiby" + command,
				msg = name,
				result = "ok",
				data = record
				});
			using var encrypt = aes.CreateEncryptor ();
			byte[] reply = encrypt.TransformFinalBlock (plain, 0, plain.Length);
			byte[] prefix = [0x10, (byte)(reply.Length >> 24), (byte)(reply.Length >> 16), (byte)(reply.Length >> 8), (byte)reply.Length];
			await stream.WriteAsync (prefix, 0, prefix.Length, token);
			await stream.WriteAsync (reply, 0, reply.Length, token);
			}
		}

	private static async Task<byte[]> ReadAsync (Stream stream, int length, CancellationToken token)
		{
		byte[] buffer = new byte[length];
		int offset = 0;
		while (offset < length)
			{
			int read = await stream.ReadAsync (buffer, offset, length - offset, token);
			if (read == 0)
				throw new EndOfStreamException ();
			offset += read;
			}
		return buffer;
		}
	}