namespace Chubb.Contracts;

public sealed class ExchangeRateOptions
{
    public const string SectionName = "ExchangeRates";

    public string ReportingCurrency { get; set; } = "MYR";

    /// <summary>Units of foreign currency per one unit of reporting currency (MYR).</summary>
    public Dictionary<string, decimal> Rates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class MoneyConverter
{
    public static decimal GetRate(string currency, ExchangeRateOptions options)
    {
        if (string.IsNullOrWhiteSpace(currency))
        {
            throw new InvalidOperationException("Currency is required.");
        }

        var code = currency.Trim().ToUpperInvariant();
        var rates = new Dictionary<string, decimal>(options.Rates, StringComparer.OrdinalIgnoreCase);
        if (!rates.TryGetValue(code, out var rate) || rate <= 0)
        {
            throw new InvalidOperationException($"No exchange rate is configured for currency '{currency}'.");
        }

        return rate;
    }

    public static decimal ToReporting(decimal amount, string currency, ExchangeRateOptions options)
    {
        var rate = GetRate(currency, options);
        return Math.Round(amount / rate, 2, MidpointRounding.AwayFromZero);
    }
}
