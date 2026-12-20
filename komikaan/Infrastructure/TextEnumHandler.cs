using Dapper;
using System.Data;

namespace komikaan.Infrastructure
{
    /// <summary>
    /// Maps a text column to an enum, ignoring case. Dapper's built-in handling expects the stored
    /// text to match a member name exactly, and the schema stores the lifecycle lower-case
    /// (<c>queued</c>), so without this the column would not deserialise at all.
    /// </summary>
    public sealed class TextEnumHandler<TEnum> : SqlMapper.TypeHandler<TEnum>
        where TEnum : struct, Enum
    {
        public override void SetValue(IDbDataParameter parameter, TEnum value)
        {
            parameter.Value = value.ToString().ToLowerInvariant();
        }

        public override TEnum Parse(object value)
        {
            return value switch
            {
                TEnum typed => typed,
                string text => Enum.TryParse<TEnum>(text, ignoreCase: true, out var parsed)
                    ? parsed
                    : throw new DataException($"'{text}' is not a valid {typeof(TEnum).Name}"),
                _ => throw new DataException($"Cannot convert {value?.GetType().Name ?? "null"} to {typeof(TEnum).Name}")
            };
        }
    }
}
