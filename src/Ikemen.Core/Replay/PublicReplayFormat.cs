using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ikemen.Core.Replay;

internal static class PublicReplayFormat
{
    internal const int ControllerBytes = sizeof(short) + 6;
    internal const int FrameBytes = ReplayControllerInput.ControllerCount * ControllerBytes;
    internal static ReadOnlySpan<byte> SyncMagic => "IKRPLSYN"u8;
    private static ReadOnlySpan<byte> HeaderMagic => "IKRPLCFG"u8;
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    // Ikemen GO v1.0.0 src/netplay.go, readReplayHeader and OpenReplayFile.
    public static PublicReplayHeader ReadHeader(Stream stream)
    {
        Span<byte> magic = stackalloc byte[HeaderMagic.Length];
        ReadRequired(stream, magic, "Missing replay header.");
        if (!magic.SequenceEqual(HeaderMagic))
            throw new InvalidDataException("Invalid replay header magic.");

        Span<byte> versionBytes = stackalloc byte[sizeof(ushort)];
        ReadRequired(stream, versionBytes, "Truncated replay format version.");
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(versionBytes);
        if (version != PublicReplayHeader.SupportedFormatVersion)
            throw new InvalidDataException($"Unsupported replay format version: {version}.");

        Span<byte> lengthBytes = stackalloc byte[sizeof(uint)];
        ReadRequired(stream, lengthBytes, "Truncated replay header length.");
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(lengthBytes);
        if (length > stream.Length - stream.Position)
            throw new InvalidDataException("Truncated replay header settings.");
        if (length > Array.MaxLength)
            throw new InvalidDataException("Replay header settings exceed the supported array length.");

        var body = new byte[(int)length];
        ReadRequired(stream, body, "Truncated replay header settings.");
        HeaderSettings? settings;
        try
        {
            settings = JsonSerializer.Deserialize<HeaderSettings>(body, Json);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Invalid replay header settings.", error);
        }
        ushort syncVersion = settings?.SyncVersion ?? 0;
        if (syncVersion != PublicReplayHeader.SupportedSyncVersion)
            throw new InvalidDataException($"Unsupported replay sync config version: {syncVersion}.");
        return new PublicReplayHeader(ReadSettings(settings?.Strict), ReadSettings(settings?.Host),
            settings?.ContentFingerprint ?? "");
    }

    private static IEnumerable<ReplaySetting>? ReadSettings(SettingEntry?[]? entries) =>
        entries?.Select(entry => new ReplaySetting(entry?.Path ?? "", entry?.Value ?? ""));

    public static void WriteHeader(Stream stream, PublicReplayHeader header)
    {
        using var body = new MemoryStream();
        using (var json = new Utf8JsonWriter(body))
        {
            json.WriteStartObject();
            json.WriteNumber("format_version", header.FormatVersion);
            json.WriteNumber("sync_version", header.SyncVersion);
            WriteSettings(json, "strict", header.Strict);
            WriteSettings(json, "host", header.Host);
            if (header.ContentFingerprint.Length > 0)
                WriteJsonString(json, "content_fingerprint", header.ContentFingerprint);
            json.WriteEndObject();
        }

        Span<byte> prefix = stackalloc byte[HeaderMagic.Length + sizeof(ushort) + sizeof(uint)];
        HeaderMagic.CopyTo(prefix);
        var fields = prefix[HeaderMagic.Length..];
        BinaryPrimitives.WriteUInt16LittleEndian(fields, header.FormatVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(fields[sizeof(ushort)..], (uint)body.Length);
        stream.Write(prefix);
        stream.Write(body.GetBuffer().AsSpan(0, (int)body.Length));
    }

    private static void WriteSettings(Utf8JsonWriter json, string name, IReadOnlyList<ReplaySetting> settings)
    {
        if (settings.Count == 0)
            return;
        json.WriteStartArray(name);
        foreach (var entry in settings)
        {
            json.WriteStartObject();
            WriteJsonString(json, "path", entry.Path);
            WriteJsonString(json, "value", entry.Value);
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }

    private static void WriteJsonString(Utf8JsonWriter json, string name, string value)
    {
        // Match Go json.Marshal's escaping, including literal UTF-8 and lowercase HTML escapes.
        var quoted = new StringBuilder(value.Length + 2).Append('"');
        foreach (char character in value)
        {
            string? escaped = character switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\b' => "\\b",
                '\t' => "\\t",
                '\n' => "\\n",
                '\f' => "\\f",
                '\r' => "\\r",
                '<' or '>' or '&' or '\u2028' or '\u2029' or < ' ' =>
                    "\\u" + ((int)character).ToString("x4", CultureInfo.InvariantCulture),
                _ => null,
            };
            if (escaped is null)
                quoted.Append(character);
            else
                quoted.Append(escaped);
        }
        quoted.Append('"');
        json.WritePropertyName(name);
        json.WriteRawValue(Encoding.UTF8.GetBytes(quoted.ToString()), skipInputValidation: true);
    }

    public static ReplayControllerInput ReadInput(ReadOnlySpan<byte> payload) => new(
        (InputBits)BinaryPrimitives.ReadInt16LittleEndian(payload),
        new PlayerAnalogInput(unchecked((sbyte)payload[2]), unchecked((sbyte)payload[3]), unchecked((sbyte)payload[4]),
            unchecked((sbyte)payload[5]), unchecked((sbyte)payload[6]), unchecked((sbyte)payload[7])));

    public static void WriteInput(Span<byte> payload, ReplayControllerInput input)
    {
        BinaryPrimitives.WriteInt16LittleEndian(payload, (short)input.Buttons);
        payload[2] = unchecked((byte)input.Analog.LeftX);
        payload[3] = unchecked((byte)input.Analog.LeftY);
        payload[4] = unchecked((byte)input.Analog.RightX);
        payload[5] = unchecked((byte)input.Analog.RightY);
        payload[6] = unchecked((byte)input.Analog.LeftTrigger);
        payload[7] = unchecked((byte)input.Analog.RightTrigger);
    }

    public static void ReadRequired(Stream stream, Span<byte> buffer, string truncatedMessage)
    {
        if (stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false) != buffer.Length)
            throw new InvalidDataException(truncatedMessage);
    }

    private sealed class HeaderSettings
    {
        // The binary version takes precedence, but Go still validates the JSON field's type.
        [JsonPropertyName("format_version")] public ushort? FormatVersion { get; set; }
        [JsonPropertyName("sync_version")] public ushort? SyncVersion { get; set; }
        [JsonPropertyName("strict")] public SettingEntry?[]? Strict { get; set; }
        [JsonPropertyName("host")] public SettingEntry?[]? Host { get; set; }
        [JsonPropertyName("content_fingerprint")] public string? ContentFingerprint { get; set; }
    }

    private sealed class SettingEntry
    {
        [JsonPropertyName("path")] public string? Path { get; set; }
        [JsonPropertyName("value")] public string? Value { get; set; }
    }
}
