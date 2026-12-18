// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// Protocol references and third-party notices: see ATTRIBUTIONS.md and THIRD-PARTY-NOTICES.txt.

using System;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LgSoundbar.Client;

/// <summary>A local network client for one LG soundbar. Each operation opens a bounded request session.</summary>
public sealed partial class SoundbarClient
	{
	private const string Speaker = "SPK_LIST_VIEW_INFO";
	private const string Function = "FUNC_VIEW_INFO";
	// LG's fixed protocol material and wire format are documented by python-temescal (Apache-2.0).
	private static readonly byte[] ProtocolKey = Encoding.ASCII.GetBytes ("T^&*J%^7tr~4^%^&I(o%^!jIJ__+a0 k");
	private static readonly byte[] ProtocolIv = Encoding.ASCII.GetBytes ("'%^Ur7gy$~t+f)%@");
	private readonly string _host;
	private readonly int _port;

	/// <summary>Creates a client for the supplied soundbar hostname or IP address.</summary>
	/// <param name="host">The target device hostname or IP address.</param>
	public SoundbarClient (string host) : this (host, 9741) { }

	internal SoundbarClient (string host, int port)
		{
		if (host is null)
			throw new ArgumentNullException (nameof (host));
		_host = host.Trim ();
		_port = port;
		if (Uri.CheckHostName (_host) == UriHostNameType.Unknown)
			throw new ArgumentException ("Enter a soundbar IP address or hostname.", nameof (host));
		}

	/// <summary>Returns the soundbar model name.</summary>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public async Task<string> ReadModelAsync (CancellationToken token)
	 => (await ReadDeviceInfoAsync (token).ConfigureAwait (false)).Model
			  ?? throw new IOException ("The soundbar did not identify its model.");

	/// <summary>Reads the model name, model number and model type reported by the soundbar.</summary>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public async Task<SoundbarDeviceInfo> ReadDeviceInfoAsync (CancellationToken token)
		{
		var device = await ExchangeAsync (new Message<Parameters> { Command = "get", Name = "PRODUCT_INFO" }, token).ConfigureAwait (false);
		return new SoundbarDeviceInfo (device.Model, device.ModelNumber, device.ModelType);
		}

	/// <summary>Reads confirmed volume, volume limit, mute and active input.</summary>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public async Task<SoundbarState> ReadStateAsync (CancellationToken token)
		{
		var status = await ExchangeAsync (new Message<Parameters> { Command = "get", Name = Speaker }, token).ConfigureAwait (false);
		if (status.Volume is not int volume || status.Maximum is not int maximum || maximum <= 0 ||
			 volume < 0 || volume > maximum || status.Muted is not bool muted)
			throw new IOException ("The soundbar did not return usable volume and mute feedback.");
		return new SoundbarState (volume, maximum, muted, status.Input);
		}

	/// <summary>Reads the current input and advertised input codes.</summary>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public async Task<SoundbarInputs> ReadInputsAsync (CancellationToken token)
		{
		var status = await ExchangeAsync (new Message<Parameters> { Command = "get", Name = Function }, token).ConfigureAwait (false);
		if (status.Input is not int input || input < 0)
			throw new IOException ("The soundbar did not report its current input.");
		return new SoundbarInputs (input, status.Inputs ?? Array.Empty<int> ());
		}

	/// <summary>Requests an input and checks readback, accepting any supplied equivalent input codes.</summary>
	/// <param name="input">The device-reported input identifier.</param>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <param name="equivalentInputs">Additional input codes accepted as equivalent to the requested input.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public async Task<int> SetInputAsync (int input, CancellationToken token, params int[] equivalentInputs)
		{
		if (input < 0)
			throw new ArgumentOutOfRangeException (nameof (input));
		if (equivalentInputs is null)
			throw new ArgumentNullException (nameof (equivalentInputs));
		var state = await ReadInputsAsync (token).ConfigureAwait (false);
		if (Matches (state.Current))
			return state.Current;
		await ExchangeAsync (new Message<Parameters> { Command = "set", Name = Function, Payload = new Parameters { Input = input } }, token).ConfigureAwait (false);
		for (int attempt = 0; attempt < 8; attempt++)
			{
			state = await ReadInputsAsync (token).ConfigureAwait (false);
			if (Matches (state.Current))
				return state.Current;
			await Task.Delay (250, token).ConfigureAwait (false);
			}
		throw new SoundbarInputNotConfirmedException (input, state.Current);

		bool Matches (int current) => current == input || Array.IndexOf (equivalentInputs, current) >= 0;
		}

	/// <summary>Sets an absolute volume within the reported range and confirms the change.</summary>
	/// <param name="previous">The most recent confirmed soundbar audio state.</param>
	/// <param name="volume">The requested device volume.</param>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public Task<SoundbarState> SetVolumeAsync (SoundbarState previous, int volume, CancellationToken token)
		{
		if (volume < 0 || volume > previous.Maximum)
			throw new ArgumentOutOfRangeException (nameof (volume));
		return previous.Volume == volume ? Task.FromResult (previous) : SetAsync (new Parameters { Volume = volume }, token);
		}

	/// <summary>Sets an absolute mute state and confirms the change.</summary>
	/// <param name="previous">The most recent confirmed soundbar audio state.</param>
	/// <param name="muted">The requested mute state.</param>
	/// <param name="token">Cancellation token for the operation.</param>
	/// <returns>A task representing the asynchronous operation.</returns>
	public Task<SoundbarState> SetMuteAsync (SoundbarState previous, bool muted, CancellationToken token)
		 => previous.Muted == muted ? Task.FromResult (previous) : SetAsync (new Parameters { Muted = muted }, token);

	private async Task<SoundbarState> SetAsync (Parameters requested, CancellationToken token)
		{
		await ExchangeAsync (new Message<Parameters> { Command = "set", Name = Speaker, Payload = requested }, token).ConfigureAwait (false);
		for (int attempt = 0; attempt < 8; attempt++)
			{
			var state = await ReadStateAsync (token).ConfigureAwait (false);
			if ((requested.Volume == null || requested.Volume == state.Volume) &&
				 (requested.Muted == null || requested.Muted == state.Muted))
				return state;
			await Task.Delay (250, token).ConfigureAwait (false);
			}
		throw new IOException ("The soundbar did not confirm the requested audio setting.");
		}

	private async Task<T> ExchangeAsync<T> (Message<T> request, CancellationToken token) where T : class
		{
		using var deadline = CancellationTokenSource.CreateLinkedTokenSource (token);
		deadline.CancelAfter (TimeSpan.FromSeconds (4));
		var ct = deadline.Token;
		using var client = new TcpClient ();
		using var cancellation = ct.Register (client.Dispose);
		try
			{
			await client.ConnectAsync (_host, _port).ConfigureAwait (false);
			using var stream = client.GetStream ();
			using var aes = Aes.Create ();
			aes.Key = ProtocolKey;
			aes.IV = ProtocolIv;
			using var encrypt = aes.CreateEncryptor ();
			byte[] plain = Encode (request);
			byte[] packet = encrypt.TransformFinalBlock (plain, 0, plain.Length);
			byte[] header = { 0x10, (byte)(packet.Length >> 24), (byte)(packet.Length >> 16), (byte)(packet.Length >> 8), (byte)packet.Length };
			await stream.WriteAsync (header, 0, header.Length, ct).ConfigureAwait (false);
			await stream.WriteAsync (packet, 0, packet.Length, ct).ConfigureAwait (false);
			while (true)
				{
				await FillAsync (stream, header, ct).ConfigureAwait (false);
				int size = header[1] << 24 | header[2] << 16 | header[3] << 8 | header[4];
				if (header[0] != 0x10 || size is < 16 or > 32768 || size % 16 != 0)
					throw new IOException ("The soundbar returned an invalid message header.");
				var body = new byte[size];
				await FillAsync (stream, body, ct).ConfigureAwait (false);
				using var decrypt = aes.CreateDecryptor ();
				using var message = new MemoryStream (decrypt.TransformFinalBlock (body, 0, body.Length));
				var response = JsonSerializer.Deserialize<Message<T>> (message, JsonOptions);
				if (response is null || response.Name != request.Name || response.Command != "notiby" + request.Command)
					continue;
				if (response.Result != "ok" || response.Payload is null)
					throw new IOException ("The soundbar rejected the request.");
				return response.Payload;
				}
			}
		catch (Exception) when (ct.IsCancellationRequested)
			{
			token.ThrowIfCancellationRequested ();
			throw new TimeoutException ("The soundbar did not answer within four seconds.");
			}
		}

	private static readonly JsonSerializerOptions JsonOptions = new ()
		{
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
		MaxDepth = 32
		};

	private static byte[] Encode<T> (Message<T> message) where T : class
		=> JsonSerializer.SerializeToUtf8Bytes (message, JsonOptions);

	private static async Task FillAsync (Stream stream, byte[] buffer, CancellationToken token)
		{
		int offset = 0;
		while (offset < buffer.Length)
			{
			int read = await stream.ReadAsync (buffer, offset, buffer.Length - offset, token).ConfigureAwait (false);
			if (read == 0)
				throw new EndOfStreamException ("The soundbar closed the connection.");
			offset += read;
			}
		}
	private sealed class Message<T> where T : class
		{
		public Message ()
			{
			}
		[JsonPropertyName ("cmd")]
		public string? Command
			{
			get; set;
			}
		[JsonPropertyName ("msg")]
		public string? Name
			{
			get; set;
			}
		[JsonPropertyName ("result")]
		public string? Result
			{
			get; set;
			}
		[JsonPropertyName ("data")]
		public T? Payload
			{
			get; set;
			}
		}
	private sealed class Parameters
		{
		public Parameters ()
			{
			}
		[JsonPropertyName ("s_model_name")]
		public string? Model
			{
			get; set;
			}
		[JsonPropertyName ("i_model_no")]
		public int? ModelNumber
			{
			get; set;
			}
		[JsonPropertyName ("i_model_type")]
		public int? ModelType
			{
			get; set;
			}
		[JsonPropertyName ("i_vol")]
		public int? Volume
			{
			get; set;
			}
		[JsonPropertyName ("i_vol_max")]
		public int? Maximum
			{
			get; set;
			}
		[JsonPropertyName ("b_mute")]
		public bool? Muted
			{
			get; set;
			}
		[JsonPropertyName ("i_curr_func")]
		public int? Input
			{
			get; set;
			}
		[JsonPropertyName ("ai_func_list")]
		public int[]? Inputs
			{
			get; set;
			}
		}
	}

/// <summary>Device identity reported by a soundbar.</summary>
public sealed class SoundbarDeviceInfo
	{
	internal SoundbarDeviceInfo (string? model, int? modelNumber, int? modelType)
		{
		Model = model;
		ModelNumber = modelNumber;
		ModelType = modelType;
		}
	/// <summary>The advertised model name, if available.</summary>
	/// <value>The advertised model name, if available.</value>
	public string? Model
		{
		get;
		}
	/// <summary>The advertised model number, if available.</summary>
	/// <value>The advertised model number, if available.</value>
	public int? ModelNumber
		{
		get;
		}
	/// <summary>The advertised model type, if available.</summary>
	/// <value>The advertised model type, if available.</value>
	public int? ModelType
		{
		get;
		}
	}

/// <summary>Current and available input codes.</summary>
public sealed class SoundbarInputs
	{
	internal SoundbarInputs (int current, int[] available)
		{
		Current = current;
		Available = Array.AsReadOnly (available);
		}
	/// <summary>The currently selected input code.</summary>
	/// <value>The currently selected input code.</value>
	public int Current
		{
		get;
		}
	/// <summary>The input codes reported by the soundbar.</summary>
	/// <value>The input codes reported by the soundbar.</value>
	public System.Collections.Generic.IReadOnlyList<int> Available
		{
		get;
		}
	}

/// <summary>Indicates that a requested input did not appear in device feedback.</summary>
public sealed class SoundbarInputNotConfirmedException : IOException
	{
	internal SoundbarInputNotConfirmedException (int requested, int current)
		: base ($"The soundbar reported input {current} after requesting {requested}.")
		{
		Requested = requested;
		Current = current;
		}
	/// <summary>The requested input code.</summary>
	/// <value>The requested input code.</value>
	public int Requested
		{
		get;
		}
	/// <summary>The currently selected input code.</summary>
	/// <value>The currently selected input code.</value>
	public int Current
		{
		get;
		}
	}

/// <summary>Confirmed soundbar volume, mute and input feedback.</summary>
public sealed class SoundbarState
	{
	internal SoundbarState (int volume, int maximum, bool muted, int? input)
		{
		Volume = volume;
		Maximum = maximum;
		Muted = muted;
		Input = input;
		}

	/// <summary>The current device volume.</summary>
	/// <value>The current device volume.</value>
	public int Volume
		{
		get;
		}
	/// <summary>The maximum device volume.</summary>
	/// <value>The maximum device volume.</value>
	public int Maximum
		{
		get;
		}
	/// <summary>Whether the soundbar is muted.</summary>
	/// <value>Whether the soundbar is muted.</value>
	public bool Muted
		{
		get;
		}
	/// <summary>The active input code, if available.</summary>
	/// <value>The active input code, if available.</value>
	public int? Input
		{
		get;
		}
	}