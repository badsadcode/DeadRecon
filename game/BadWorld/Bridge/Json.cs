#nullable enable   // games may compile this with nullable references off
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Serialization;
using System.Text.Json;
using System.Text;
using System.Threading;

namespace BadWorld.Bridge;

/// <summary>JSON settings shared by every BadWORLD file: camelCase, readable, vectors as short arrays.</summary>
public static class Json
{
    public static readonly JsonSerializerOptions Options = Create(indented: true);
    /// <summary>Same, on one line: for files with one record per line.</summary>
    public static readonly JsonSerializerOptions Compact = Create(indented: false);

    private static JsonSerializerOptions Create(bool indented)
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = indented,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            // Files, not HTML: write "+Y" and "Hunters' camp" as they are, not as + and '.
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        o.Converters.Add(new Vec3dConverter());
        o.Converters.Add(new Vector3Converter());
        o.Converters.Add(new QuaternionConverter());
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return o;
    }

    public static T Read<T>(string path) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)
        ?? throw new InvalidDataException($"{path} is empty.");

    /// <summary>
    /// Write atomically: to a temporary file next to the target, then replace it. A crash or a full disk never
    /// leaves a half-written file where a good one was.
    /// </summary>
    public static void Write<T>(string path, T value)
    {
        string json = JsonSerializer.Serialize(value, Options);
        WriteAllTextAtomic(path, json);
    }

    /// <summary>
    /// Write an object whose last property is a big list with one item per line: compact (a forest is a hundred
    /// thousand items) yet every change in Git is one line.
    /// </summary>
    public static string OnePerLine<T>(IEnumerable<KeyValuePair<string, object?>> header, string listName, IEnumerable<T> items)
    {
        var sb = new StringBuilder("{\n");
        foreach (var (k, v) in header) sb.Append("  ").Append(JsonSerializer.Serialize(k)).Append(": ").Append(JsonSerializer.Serialize(v, Compact)).Append(",\n");
        sb.Append("  ").Append(JsonSerializer.Serialize(listName)).Append(": [");
        bool first = true;
        foreach (var item in items)
        {
            sb.Append(first ? "\n    " : ",\n    ").Append(JsonSerializer.Serialize(item, Compact));
            first = false;
        }
        sb.Append(first ? "]\n}\n" : "\n  ]\n}\n");
        return sb.ToString();
    }

    public static void WriteAllTextAtomic(string path, string text) =>
        WriteAllBytesAtomic(path, new UTF8Encoding(false).GetBytes(text));

    public static void WriteAllBytesAtomic(string path, byte[] bytes)
    {
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temp = full + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        File.WriteAllBytes(temp, bytes);
        if (File.Exists(full)) File.Replace(temp, full, null);
        else File.Move(temp, full);
    }

    // Numbers are written with up to 4 decimals for positions (0.1 mm) and 6 for rotations: diffs stay readable.
    private static double Round(double v, int digits) => Math.Round(v, digits, MidpointRounding.ToEven);

    private static double[] ReadArray(ref Utf8JsonReader reader, int count)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Expected an array of numbers.");
        var values = new double[count];
        int i = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (i >= count) throw new JsonException($"Expected {count} numbers.");
            values[i++] = reader.GetDouble();
        }
        if (i != count) throw new JsonException($"Expected {count} numbers, got {i}.");
        return values;
    }

    private sealed class Vec3dConverter : JsonConverter<Vec3d>
    {
        public override Vec3d Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        { var a = ReadArray(ref r, 3); return new Vec3d(a[0], a[1], a[2]); }

        public override void Write(Utf8JsonWriter w, Vec3d v, JsonSerializerOptions o)
        {
            w.WriteStartArray();
            w.WriteNumberValue(Round(v.X, 4)); w.WriteNumberValue(Round(v.Y, 4)); w.WriteNumberValue(Round(v.Z, 4));
            w.WriteEndArray();
        }
    }

    private sealed class Vector3Converter : JsonConverter<Vector3>
    {
        public override Vector3 Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        { var a = ReadArray(ref r, 3); return new Vector3((float)a[0], (float)a[1], (float)a[2]); }

        public override void Write(Utf8JsonWriter w, Vector3 v, JsonSerializerOptions o)
        {
            w.WriteStartArray();
            w.WriteNumberValue(Round(v.X, 5)); w.WriteNumberValue(Round(v.Y, 5)); w.WriteNumberValue(Round(v.Z, 5));
            w.WriteEndArray();
        }
    }

    private sealed class QuaternionConverter : JsonConverter<Quaternion>
    {
        public override Quaternion Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        { var a = ReadArray(ref r, 4); return Quaternion.Normalize(new Quaternion((float)a[0], (float)a[1], (float)a[2], (float)a[3])); }

        public override void Write(Utf8JsonWriter w, Quaternion q, JsonSerializerOptions o)
        {
            w.WriteStartArray();
            w.WriteNumberValue(Round(q.X, 6)); w.WriteNumberValue(Round(q.Y, 6));
            w.WriteNumberValue(Round(q.Z, 6)); w.WriteNumberValue(Round(q.W, 6));
            w.WriteEndArray();
        }
    }
}
