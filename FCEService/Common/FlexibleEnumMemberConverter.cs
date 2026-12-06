using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FCEService.Common
{
    /// <summary>
    /// JSON converter for FCE enums that reads every form the API itself produces:
    /// the EnumMember value ("Get Fitter"), the member name ("GetFitter", which response
    /// DTOs emit via ToString()) and the numeric value. Matching ignores case, spaces,
    /// hyphens and underscores. Writes the EnumMember value (or the name if there is none),
    /// as the previous converter did.
    /// </summary>
    public sealed class FlexibleEnumMemberConverter<TEnum> : JsonConverter<TEnum>
        where TEnum : struct, Enum
    {
        private static readonly Dictionary<string, TEnum> ReadMap = BuildReadMap();
        private static readonly Dictionary<TEnum, string> WriteMap = BuildWriteMap();

        public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var number))
            {
                var value = (TEnum)Enum.ToObject(typeof(TEnum), number);
                if (Enum.IsDefined(value))
                    return value;
            }
            else if (reader.TokenType == JsonTokenType.String)
            {
                var text = reader.GetString();
                if (text is not null && ReadMap.TryGetValue(Normalize(text), out var value))
                    return value;
            }

            throw new JsonException(
                $"Invalid value for {typeof(TEnum).Name}. Allowed: {string.Join(", ", WriteMap.Values)}.");
        }

        public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options) =>
            writer.WriteStringValue(WriteMap.TryGetValue(value, out var text) ? text : value.ToString());

        /// <summary>Parses any accepted form; used where enums arrive outside JSON bodies.</summary>
        public static bool TryParse(string? text, out TEnum value)
        {
            value = default;
            return text is not null && ReadMap.TryGetValue(Normalize(text), out value);
        }

        private static string Normalize(string text) =>
            new string(text.Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_').ToArray())
                .ToLowerInvariant();

        private static IEnumerable<(FieldInfo Field, TEnum Value, string? Member)> Fields() =>
            typeof(TEnum).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Select(f => (f, (TEnum)f.GetValue(null)!, f.GetCustomAttribute<EnumMemberAttribute>()?.Value));

        private static Dictionary<string, TEnum> BuildReadMap()
        {
            var map = new Dictionary<string, TEnum>();
            foreach (var (field, value, member) in Fields())
            {
                map.TryAdd(Normalize(field.Name), value);
                if (member is not null)
                    map.TryAdd(Normalize(member), value);
            }
            return map;
        }

        private static Dictionary<TEnum, string> BuildWriteMap() =>
            Fields().ToDictionary(x => x.Value, x => x.Member ?? x.Field.Name);
    }
}
