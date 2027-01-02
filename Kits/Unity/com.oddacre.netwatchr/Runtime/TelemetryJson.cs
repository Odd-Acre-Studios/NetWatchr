using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;

namespace OddAcre.NetWatchr
{
    /// <summary>
    /// One JSON object per line, the same shape on the wire and in the log files: compact, numbers as numbers,
    /// times as seconds since the session started (<c>t</c>) and as UTC (<c>utc</c>).
    /// </summary>
    internal static class TelemetryJson
    {
        public static string Line(Action<JsonTextWriter> body)
        {
            using StringWriter text = new StringWriter(CultureInfo.InvariantCulture);
            using (JsonTextWriter json = new JsonTextWriter(text) { Formatting = Formatting.None, FloatFormatHandling = FloatFormatHandling.String })
            {
                json.WriteStartObject();
                body(json);
                json.WriteEndObject();
            }
            return text.ToString();
        }

        /// <param name="ago">How many seconds before now it was.</param>
        public static void Stamp(JsonTextWriter json, string type, double seconds, double ago = 0.0)
        {
            json.WritePropertyName("type");
            json.WriteValue(type);
            json.WritePropertyName("t");
            json.WriteValue(Math.Round(seconds, 3, MidpointRounding.AwayFromZero));
            json.WritePropertyName("utc");
            json.WriteValue(DateTime.UtcNow.AddSeconds(-ago).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
        }

        /// <summary>A field's value as JSON: numbers and flags as themselves, anything else as its invariant text.</summary>
        public static void Value(JsonTextWriter json, object? value)
        {
            switch (value)
            {
                case null:
                    json.WriteNull();
                    break;
                case bool flag:
                    json.WriteValue(flag);
                    break;
                case int or long or short or byte or uint or ushort or ulong or sbyte:
                    json.WriteValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
                    break;
                case float number:
                    json.WriteValue(Math.Round((double)number, 4, MidpointRounding.AwayFromZero));
                    break;
                case double number:
                    json.WriteValue(Math.Round(number, 4, MidpointRounding.AwayFromZero));
                    break;
                case IFormattable formattable:
                    json.WriteValue(formattable.ToString(null, CultureInfo.InvariantCulture));
                    break;
                default:
                    json.WriteValue(value.ToString() ?? string.Empty);
                    break;
            }
        }

        public static void Fields(JsonTextWriter json, IReadOnlyList<(string Key, object? Value)> fields)
        {
            json.WritePropertyName("fields");
            json.WriteStartObject();
            foreach ((string key, object? value) in fields)
            {
                json.WritePropertyName(key);
                Value(json, value);
            }
            json.WriteEndObject();
        }
    }
}
