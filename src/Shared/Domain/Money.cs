using System.Globalization;

namespace LedgerFlow.Shared.Domain;

/// <summary>
/// Immutable decimal-based monetary Value Object enforcing currency safety and deterministic rounding.
/// All financial arithmetic uses System.Decimal with MidpointRounding.ToEven (banker's rounding).
/// </summary>
public sealed record Money : IComparable<Money>
{
    public const int Scale = 4;

    public static readonly HashSet<string> SupportedCurrencies = new(StringComparer.OrdinalIgnoreCase)
    {
        "TRY", "USD", "EUR", "GBP", "CHF"
    };

    public decimal Amount { get; }
    public string Currency { get; }

    private Money()
    {
        Amount = 0m;
        Currency = "TRY";
    }

    public Money(decimal amount, string currency)
    {
        if (string.IsNullOrWhiteSpace(currency))
            throw new DomainException("Currency code is required.");

        var normalized = currency.Trim().ToUpperInvariant();
        if (normalized.Length != 3 || !SupportedCurrencies.Contains(normalized))
            throw new DomainException($"Unsupported ISO-4217 currency code: '{currency}'. Supported: {string.Join(", ", SupportedCurrencies)}.");

        Amount = decimal.Round(amount, Scale, MidpointRounding.ToEven);
        Currency = normalized;
    }

    public static Money Zero(string currency = "TRY") => new(0m, currency);

    public static Money Of(decimal amount, string currency = "TRY") => new(amount, currency);

    public bool IsZero => Amount == 0m;
    public bool IsPositive => Amount > 0m;
    public bool IsNegative => Amount < 0m;

    public Money RoundForDisplay() => new(decimal.Round(Amount, 2, MidpointRounding.ToEven), Currency);

    public Money Abs() => new(Math.Abs(Amount), Currency);

    public Money Negate() => new(-Amount, Currency);

    public Money Add(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(Amount + other.Amount, Currency);
    }

    public Money Subtract(Money other)
    {
        EnsureSameCurrency(other);
        return new Money(Amount - other.Amount, Currency);
    }

    public Money Multiply(decimal factor) => new(Amount * factor, Currency);

    public Money Percentage(decimal ratePercent)
    {
        if (ratePercent < 0m || ratePercent > 100m)
            throw new DomainException($"Tax/percentage rate '{ratePercent}' must be between 0 and 100.");

        return new Money(Amount * (ratePercent / 100m), Currency);
    }

    public static Money operator +(Money left, Money right) => left.Add(right);
    public static Money operator -(Money left, Money right) => left.Subtract(right);
    public static Money operator *(Money money, decimal factor) => money.Multiply(factor);
    public static Money operator -(Money money) => money.Negate();

    public int CompareTo(Money? other)
    {
        if (other is null) return 1;
        EnsureSameCurrency(other);
        return Amount.CompareTo(other.Amount);
    }

    public static bool operator >(Money a, Money b) => a.CompareTo(b) > 0;
    public static bool operator <(Money a, Money b) => a.CompareTo(b) < 0;
    public static bool operator >=(Money a, Money b) => a.CompareTo(b) >= 0;
    public static bool operator <=(Money a, Money b) => a.CompareTo(b) <= 0;

    private void EnsureSameCurrency(Money other)
    {
        if (!string.Equals(Currency, other.Currency, StringComparison.OrdinalIgnoreCase))
            throw new DomainException($"Currency mismatch: cannot operate on {Currency} and {other.Currency}.");
    }

    public override string ToString() => $"{Amount.ToString("N2", CultureInfo.InvariantCulture)} {Currency}";
}
