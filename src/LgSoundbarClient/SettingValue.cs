// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// Protocol references and third-party notices: see ATTRIBUTIONS.md and THIRD-PARTY-NOTICES.txt.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace LgSoundbar.Client;

// View records contain model-specific field names. The dictionary retains those names,
// with a typed value for each supported scalar or numeric list.
[JsonConverter (typeof (SettingValueConverter))]
internal readonly struct SettingValue
	{
	internal SettingValue (int integer) => Integer = integer;
	internal SettingValue (bool boolean) => Boolean = boolean;
	internal SettingValue (int[] integers) => Integers = integers;

	internal int? Integer
		{
		get;
		}
	internal bool? Boolean
		{
		get;
		}
	internal int[]? Integers
		{
		get;
		}

	internal bool SameKind (SettingValue other) =>
		Integer.HasValue && other.Integer.HasValue || Boolean.HasValue && other.Boolean.HasValue;
	}

internal sealed class SettingValueConverter : JsonConverter<SettingValue>
	{
	public override SettingValue Read (ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
		{
		switch (reader.TokenType)
			{
			case JsonTokenType.Number when reader.TryGetInt32 (out int integer):
				return new SettingValue (integer);
			case JsonTokenType.True:
			case JsonTokenType.False:
				return new SettingValue (reader.GetBoolean ());
			case JsonTokenType.StartArray:
				var values = new List<int> ();
				while (reader.Read () && reader.TokenType != JsonTokenType.EndArray)
					{
					if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32 (out int value))
						values.Add (value);
					else
						reader.Skip ();
					}
				return new SettingValue (values.ToArray ());
			default:
				reader.Skip ();
				return default;
			}
		}

	public override void Write (Utf8JsonWriter writer, SettingValue value, JsonSerializerOptions options)
		{
		if (value.Integer is int integer)
			writer.WriteNumberValue (integer);
		else if (value.Boolean is bool boolean)
			writer.WriteBooleanValue (boolean);
		else if (value.Integers is int[] integers)
			JsonSerializer.Serialize (writer, integers, options);
		else
			writer.WriteNullValue ();
		}
	}