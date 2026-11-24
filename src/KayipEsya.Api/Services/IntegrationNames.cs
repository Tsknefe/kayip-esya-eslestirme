using System.Text.RegularExpressions;

namespace KayipEsya.Api.Services;

/// <summary>
/// Isolates demo messaging/search names from shared services.
/// Defaults preserve existing behavior without explicit configuration.
/// </summary>
internal static class IntegrationNames
{
    public static string QueueName(IConfiguration configuration) =>
        GetName(configuration["RabbitMq:QueueName"], "kayipesya.reports",
            @"\Akayipesya\.[a-z0-9._-]{1,100}\z", "RabbitMq:QueueName");

    public static string IndexName(IConfiguration configuration) =>
        GetName(configuration["Elasticsearch:IndexName"], "kayipesya-reports-v1",
            @"\Akayipesya-[a-z0-9._-]{1,100}\z", "Elasticsearch:IndexName");

    private static string GetName(string? configured, string fallback,
        string pattern, string setting)
    {
        string name = configured ?? fallback;
        if (!Regex.IsMatch(name, pattern, RegexOptions.CultureInvariant))
            throw new InvalidOperationException(
                $"{setting} must be a valid lower-case kayipesya-scoped name.");
        return name;
    }
}
