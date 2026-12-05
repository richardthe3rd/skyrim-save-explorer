using System.Globalization;
using System.Text;

namespace EssExplorer.Core.Decoding;

/// <summary>
/// JSON output in exactly the reference decoder's form (Python <c>json.dumps</c> with
/// <c>ensure_ascii=False</c>): FormId as "XXXXXXXX", bytes as lower-case hex, non-finite floats as
/// "nan"/"inf"/"-inf", floats in Python's repr. Matching byte for byte lets the C# decoder be
/// checked against the Python one by comparing output.
/// </summary>
public static class JsonOut
{
    /// <summary>
    /// Serialise decoded data. <paramref name="indent"/> null gives one line. With
    /// <paramref name="ensureAscii"/>, non-ASCII characters are written as \uXXXX (Python's default).
    /// </summary>
    public static string Dumps(object? value, int? indent = 1, bool ensureAscii = false)
    {
        var sb = new StringBuilder();
        Write(sb, value, indent, 0);
        if (!ensureAscii)
        {
            return sb.ToString();
        }

        var ascii = new StringBuilder(sb.Length);
        foreach (var c in sb.ToString())
        {
            if (c < 0x80)
            {
                ascii.Append(c);
            }
            else
            {
                ascii.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            }
        }

        return ascii.ToString();
    }

    private static void NewLine(StringBuilder sb, int? indent, int level)
    {
        if (indent is { } n)
        {
            sb.Append('\n').Append(' ', n * level);
        }
    }

    private static void Write(StringBuilder sb, object? value, int? indent, int level)
    {
        switch (value)
        {
            case null:
                sb.Append("null");
                break;
            case bool b:
                sb.Append(b ? "true" : "false");
                break;
            case FormId f:
                sb.Append('"').Append(f.ToString()).Append('"');
                break;
            case string s:
                WriteString(sb, s);
                break;
            case byte[] bytes:
                sb.Append('"').Append(Convert.ToHexStringLower(bytes)).Append('"');
                break;
            case double d:
                if (double.IsFinite(d))
                {
                    sb.Append(PythonFloat(d));
                }
                else
                {
                    sb.Append(double.IsNaN(d) ? "\"nan\"" : d > 0 ? "\"inf\"" : "\"-inf\"");
                }

                break;
            case long or int or ulong or uint or short or ushort or byte or sbyte:
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                break;
            case Record record:
                WriteRecord(sb, record, indent, level);
                break;
            case System.Collections.IEnumerable list:
                WriteList(sb, list, indent, level);
                break;
            default:
                throw new ArgumentException($"cannot write {value.GetType()} as JSON", nameof(value));
        }
    }

    private static void WriteRecord(StringBuilder sb, Record record, int? indent, int level)
    {
        if (record.Count == 0)
        {
            sb.Append("{}");
            return;
        }

        sb.Append('{');
        var first = true;
        foreach (var (key, v) in record)
        {
            if (!first)
            {
                sb.Append(indent is null ? ", " : ",");
            }

            first = false;
            NewLine(sb, indent, level + 1);
            WriteString(sb, key);
            sb.Append(": ");
            Write(sb, v, indent, level + 1);
        }

        NewLine(sb, indent, level);
        sb.Append('}');
    }

    private static void WriteList(StringBuilder sb, System.Collections.IEnumerable list, int? indent, int level)
    {
        var first = true;
        sb.Append('[');
        foreach (var v in list)
        {
            if (!first)
            {
                sb.Append(indent is null ? ", " : ",");
            }

            first = false;
            NewLine(sb, indent, level + 1);
            Write(sb, v, indent, level + 1);
        }

        if (first)
        {
            sb.Append(']');
            return;
        }

        NewLine(sb, indent, level);
        sb.Append(']');
    }

    private static void WriteString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        sb.Append('"');
    }

    /// <summary>
    /// Python's <c>repr(float)</c>: the shortest digits that round-trip, in fixed notation when the
    /// decimal exponent is in [-4, 16), otherwise as d.ddde+XX.
    /// </summary>
    public static string PythonFloat(double d)
    {
        if (d == 0)
        {
            return double.IsNegative(d) ? "-0.0" : "0.0";
        }

        var shortest = Math.Abs(d).ToString("R", CultureInfo.InvariantCulture);
        var ePos = shortest.IndexOfAny(['E', 'e']);
        string mantissa = ePos >= 0 ? shortest[..ePos] : shortest;
        var expPart = ePos >= 0 ? int.Parse(shortest[(ePos + 1)..], CultureInfo.InvariantCulture) : 0;
        var dot = mantissa.IndexOf('.', StringComparison.Ordinal);
        var intPart = dot >= 0 ? mantissa[..dot] : mantissa;
        var fracPart = dot >= 0 ? mantissa[(dot + 1)..] : "";
        var digits = (intPart + fracPart).TrimStart('0');
        var leadingZeros = (intPart + fracPart).Length - digits.Length;
        digits = digits.TrimEnd('0');
        if (digits.Length == 0)
        {
            digits = "0";
        }

        // Position of the decimal point relative to the first significant digit.
        var exp10 = intPart.Length - leadingZeros + expPart; // value = 0.DIGITS * 10^exp10
        var sciExp = exp10 - 1;
        var sb = new StringBuilder();
        if (d < 0)
        {
            sb.Append('-');
        }

        if (sciExp is >= -4 and < 16)
        {
            if (exp10 <= 0)
            {
                sb.Append("0.").Append('0', -exp10).Append(digits);
            }
            else if (exp10 >= digits.Length)
            {
                sb.Append(digits).Append('0', exp10 - digits.Length).Append(".0");
            }
            else
            {
                sb.Append(digits, 0, exp10).Append('.').Append(digits, exp10, digits.Length - exp10);
            }
        }
        else
        {
            sb.Append(digits[0]);
            if (digits.Length > 1)
            {
                sb.Append('.').Append(digits, 1, digits.Length - 1);
            }

            sb.Append('e').Append(sciExp < 0 ? '-' : '+')
                .Append(Math.Abs(sciExp).ToString("D2", CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }
}
