using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace LedgerFlow.Shared.Domain;

/// <summary>
/// Validates International Bank Account Numbers (ISO 13616) using structural format checks and MOD-97-10 checksum.
/// </summary>
public static partial class IbanValidator
{
    private static readonly Dictionary<string, int> CountryLengths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TR"] = 26,
        ["DE"] = 22,
        ["GB"] = 22,
        ["FR"] = 27,
        ["NL"] = 18,
        ["CH"] = 21,
        ["ES"] = 24,
        ["IT"] = 27,
        ["AT"] = 20,
        ["BE"] = 16
    };

    public static string Normalize(string iban) =>
        string.IsNullOrWhiteSpace(iban)
            ? string.Empty
            : Regex.Replace(iban, @"\s+", string.Empty).ToUpperInvariant();

    public static bool IsValid(string? iban, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(iban))
        {
            error = "IBAN is required.";
            return false;
        }

        var normalized = Normalize(iban);
        if (normalized.Length < 15 || normalized.Length > 34)
        {
            error = $"IBAN length ({normalized.Length}) must be between 15 and 34 characters.";
            return false;
        }

        if (!AlphanumericPattern().IsMatch(normalized))
        {
            error = "IBAN must start with a 2-letter country code, 2 check digits, followed by alphanumeric characters.";
            return false;
        }

        var country = normalized[..2];
        if (CountryLengths.TryGetValue(country, out var expectedLen) && normalized.Length != expectedLen)
        {
            error = $"IBAN for country '{country}' must be exactly {expectedLen} characters (got {normalized.Length}).";
            return false;
        }

        // ISO 7064 MOD 97-10 check
        var rearranged = normalized[4..] + normalized[..4];
        var numericBuilder = new StringBuilder(rearranged.Length * 2);
        foreach (var ch in rearranged)
        {
            if (char.IsDigit(ch))
                numericBuilder.Append(ch);
            else
                numericBuilder.Append((ch - 'A' + 10).ToString());
        }

        if (!BigInteger.TryParse(numericBuilder.ToString(), out var value) || value % 97 != 1)
        {
            error = "IBAN failed ISO-7064 MOD-97 checksum validation.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Generates a mathematically valid IBAN for deterministic seeding and testing.
    /// </summary>
    public static string GenerateValidIban(string countryCode, string bban)
    {
        var cc = countryCode.ToUpperInvariant();
        var cleanBban = Normalize(bban);
        var rearranged = cleanBban + cc + "00";
        var numeric = new StringBuilder();
        foreach (var ch in rearranged)
        {
            numeric.Append(char.IsDigit(ch) ? ch.ToString() : (ch - 'A' + 10).ToString());
        }

        var remainder = (int)(BigInteger.Parse(numeric.ToString()) % 97);
        var checkDigits = 98 - remainder;
        return $"{cc}{checkDigits:D2}{cleanBban}";
    }

    [GeneratedRegex(@"^[A-Z]{2}[0-9]{2}[A-Z0-9]{11,30}$")]
    private static partial Regex AlphanumericPattern();
}
