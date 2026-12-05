using System.Globalization;
using System.Numerics;

namespace EssExplorer.Core.Explorer;

/// <summary>
/// Python's number formatting and rounding, so the explorer data matches the reference
/// (tools/explorer_data.py) value for value.
/// </summary>
public static class Py
{
    /// <summary>
    /// Python <c>round(x, ndigits)</c>: rounds the exact binary value half-to-even at the decimal
    /// digit, then returns the nearest double to that decimal.
    /// </summary>
    public static double Round(double x, int ndigits)
    {
        if (!double.IsFinite(x) || x == 0)
        {
            return x;
        }

        // x = m * 2^e exactly.
        var bits = BitConverter.DoubleToInt64Bits(x);
        var negative = bits < 0;
        var exp = (int)((bits >> 52) & 0x7FF);
        var frac = bits & 0xFFFFFFFFFFFFFL;
        BigInteger m = exp == 0 ? frac : frac | (1L << 52);
        var e = (exp == 0 ? 1 : exp) - 1075;

        // scaled = m * 2^e * 10^n as num/den.
        BigInteger num = m, den = BigInteger.One;
        if (e >= 0)
        {
            num <<= e;
        }
        else
        {
            den <<= -e;
        }

        if (ndigits >= 0)
        {
            num *= BigInteger.Pow(10, ndigits);
        }
        else
        {
            den *= BigInteger.Pow(10, -ndigits);
        }

        var q = BigInteger.DivRem(num, den, out var rem);
        var twice = rem * 2;
        if (twice > den || (twice == den && !q.IsEven))
        {
            q += 1;
        }

        var text = q.ToString(CultureInfo.InvariantCulture) + "e" + (-ndigits).ToString(CultureInfo.InvariantCulture);
        var result = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        return negative ? -result : result;
    }

    /// <summary>Python <c>round(x)</c>: half-to-even, to an integer.</summary>
    public static long RoundToInt(double x) => (long)Math.Round(x, MidpointRounding.ToEven);

    /// <summary>Python <c>"%g" % x</c>: 6 significant digits, trailing zeros removed.</summary>
    public static string G(double x)
    {
        if (double.IsNaN(x))
        {
            return "nan";
        }

        if (double.IsInfinity(x))
        {
            return x > 0 ? "inf" : "-inf";
        }

        if (x == 0)
        {
            return double.IsNegative(x) ? "-0" : "0";
        }

        var sci = x.ToString("E5", CultureInfo.InvariantCulture); // d.dddddE+xxx, correctly rounded
        var exp = int.Parse(sci[(sci.IndexOf('E', StringComparison.Ordinal) + 1)..], CultureInfo.InvariantCulture);
        if (exp is < -4 or >= 6)
        {
            var mant = sci[..sci.IndexOf('E', StringComparison.Ordinal)];
            if (mant.Contains('.', StringComparison.Ordinal))
            {
                mant = mant.TrimEnd('0').TrimEnd('.');
            }

            return mant + "e" + (exp < 0 ? "-" : "+") + Math.Abs(exp).ToString("D2", CultureInfo.InvariantCulture);
        }

        var s = x.ToString("F" + Math.Max(0, 5 - exp).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        if (s.Contains('.', StringComparison.Ordinal))
        {
            s = s.TrimEnd('0').TrimEnd('.');
        }

        return s;
    }

    /// <summary>Python <c>str(datetime)</c> for a naive time: microseconds only when non-zero.</summary>
    public static string DateTimeStr(DateTime t)
    {
        var micro = t.Ticks % TimeSpan.TicksPerSecond / 10;
        var main = t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        return micro == 0 ? main : main + "." + micro.ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>8 upper-case hex digits, as the game console shows form IDs.</summary>
    public static string Hex(uint formId) => formId.ToString("X8", CultureInfo.InvariantCulture);
}
