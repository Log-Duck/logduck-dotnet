using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LogDuck;

/// <summary>
/// Writes floating-point numbers the way JavaScript's <c>JSON.stringify</c> does, so the size the
/// client measures is the size the server measures. System.Text.Json writes 1e20 as <c>1E+20</c>
/// and 0.00001 as <c>1E-05</c>, which the server re-serialises as <c>100000000000000000000</c> and
/// <c>0.00001</c>: shorter here than there, so data the client accepted could be refused.
/// The value is unchanged; only its spelling is.
/// </summary>
internal static class JsNumberConverter
{
    internal sealed class Double : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetDouble();

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
            WriteNumber(writer, value);
    }

    internal sealed class Single : JsonConverter<float>
    {
        public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetSingle();

        // The server reads the float's shortest text as a double, so format that double.
        public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options) =>
            WriteNumber(writer, float.IsFinite(value)
                ? double.Parse(value.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
                : value);
    }

    private static void WriteNumber(Utf8JsonWriter writer, double value)
    {
        // NaN and infinities are not JSON: let the writer refuse them as it always has.
        if (!double.IsFinite(value) || value == 0)
        {
            writer.WriteNumberValue(value);
            return;
        }

        writer.WriteRawValue(Format(value), skipInputValidation: true);
    }

    /// <summary>ECMAScript Number::toString for a finite, non-zero double.</summary>
    internal static string Format(double value)
    {
        // "R" is the shortest text that round-trips, the same digits JavaScript picks; only the
        // notation differs. Take its digits and decimal exponent apart and lay them out again.
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        var negative = text[0] == '-';
        if (negative)
            text = text[1..];

        var exponent = 0;
        var e = text.IndexOfAny(['E', 'e']);
        if (e >= 0)
        {
            exponent = int.Parse(text[(e + 1)..], CultureInfo.InvariantCulture);
            text = text[..e];
        }

        var point = text.IndexOf('.');
        var digits = point < 0 ? text : text.Remove(point, 1);
        // n: the value is 0.<digits> x 10^n.
        var n = (point < 0 ? text.Length : point) + exponent;
        var leading = digits.Length - digits.TrimStart('0').Length;
        digits = digits.Trim('0');
        n -= leading;
        var k = digits.Length;

        var sb = new StringBuilder(negative ? "-" : "");
        if (k <= n && n <= 21)
            sb.Append(digits).Append('0', n - k);
        else if (0 < n && n <= 21)
            sb.Append(digits, 0, n).Append('.').Append(digits, n, k - n);
        else if (-6 < n && n <= 0)
            sb.Append("0.").Append('0', -n).Append(digits);
        else
        {
            sb.Append(digits[0]);
            if (k > 1)
                sb.Append('.').Append(digits, 1, k - 1);
            var exp = n - 1;
            sb.Append('e').Append(exp >= 0 ? '+' : '-').Append(Math.Abs(exp).ToString(CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }
}
