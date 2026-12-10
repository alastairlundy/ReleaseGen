namespace ReleaseGenLib.Models;

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Reads a target's <c>archiveFormats</c> key as a single string (<c>"zip"</c>), a JSON array
/// (<c>["zip","tar.gz"]</c>), or a JSON object keyed by runtime identifier whose values use the
/// same string-or-list rule. The three shapes are mutually exclusive. A rid key that appears
/// twice in the object fails parse naming the key and the rid. A token mixing a string or
/// list with a rid-keyed object fails parse with an error naming the key. The string and array
/// shapes normalize into <see cref="ArchiveFormatsSpec.Formats"/>, and the object shape into
/// <see cref="ArchiveFormatsSpec.PerRid"/>, so the strict source-generated parse never sees a
/// spec with both sides set. Any other token shape fails parse naming the key: a number, a null,
/// a non-string array entry, or a map value that is not a string or a string array. A malformed
/// value never silently degrades to the default. Unknown format strings pass through unchanged;
/// loader validation owns the unknown-format error.
/// </summary>
public sealed class ArchiveFormatsConverter : JsonConverter<ArchiveFormatsSpec>
{
    /// <summary>
    /// The manifest key this converter reads, named in every rejection.
    /// </summary>
    private const string Key = "archiveFormats";

    /// <summary>
    /// The converter also sees the JSON null token: an explicit <c>"archiveFormats": null</c>
    /// is a malformed value (absence is the way to accept the default), not an absent key.
    /// </summary>
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override ArchiveFormatsSpec Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return new ArchiveFormatsSpec([reader.GetString() ?? string.Empty]);

            case JsonTokenType.StartArray:
                return new ArchiveFormatsSpec(ReadFormatList(ref reader));

            case JsonTokenType.StartObject:
                Dictionary<string, string[]> perRid = new(StringComparer.Ordinal);

                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndObject)
                    {
                        return new ArchiveFormatsSpec(perRid);
                    }

                    if (reader.TokenType != JsonTokenType.PropertyName)
                    {
                        throw Malformed();
                    }

                    string rid = reader.GetString() ?? string.Empty;

                    if (!reader.Read())
                    {
                        throw Malformed();
                    }

                    string[] formats = reader.TokenType switch
                    {
                        JsonTokenType.String => [reader.GetString() ?? string.Empty],
                        JsonTokenType.StartArray => ReadFormatList(ref reader),
                        _ => throw Malformed(),
                    };

                    if (!perRid.TryAdd(rid, formats))
                    {
                        throw DuplicateRid(rid);
                    }
                }

                throw Malformed();

            default:
                throw Malformed();
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, ArchiveFormatsSpec value, JsonSerializerOptions options)
    {
        if (value.PerRid is not null)
        {
            writer.WriteStartObject();

            foreach ((string rid, string[] formats) in value.PerRid)
            {
                writer.WritePropertyName(rid);
                WriteFormatList(writer, formats);
            }

            writer.WriteEndObject();
            return;
        }

        WriteFormatList(writer, value.Formats);
    }

    /// <summary>
    /// Reads the string-array spelling shared by the flat list form and each rid-map value.
    /// </summary>
    private static string[] ReadFormatList(ref Utf8JsonReader reader)
    {
        List<string> formats = [];

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return [.. formats];
            }

            if (reader.TokenType != JsonTokenType.String)
            {
                throw Malformed();
            }

            formats.Add(reader.GetString() ?? string.Empty);
        }

        throw Malformed();
    }

    /// <summary>
    /// Writes one format list for the flat array and each rid-map value.
    /// </summary>
    private static void WriteFormatList(Utf8JsonWriter writer, string[] formats)
    {
        writer.WriteStartArray();

        foreach (string format in formats)
        {
            writer.WriteStringValue(format);
        }

        writer.WriteEndArray();
    }

    private static JsonException Malformed() =>
        new($"The JSON key '{Key}' must be a string, an array of strings, or an object keyed by runtime identifier with string or string-array values.");

    private static JsonException DuplicateRid(string rid) =>
        new($"The JSON key '{Key}' declares the runtime identifier '{rid}' more than once; remove the duplicate '{rid}' entry.");
}
