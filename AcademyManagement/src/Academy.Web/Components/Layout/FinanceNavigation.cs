using Microsoft.AspNetCore.WebUtilities;

namespace Academy.Web.Components.Layout;

public static class FinanceNavigation
{
    public static string? LocalReturn(string? value, string exactPath)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 8192 ||
            value.Any(c => char.IsControl(c) || c is '\\' or '#')) return null;
        return value == exactPath || value.StartsWith(exactPath + "?", StringComparison.Ordinal) ? value : null;
    }

    public static string Link(string path, IReadOnlyDictionary<string, string?> parameters) =>
        QueryHelpers.AddQueryString(path, parameters.Where(pair => pair.Value is not null)
            .ToDictionary(pair => pair.Key, pair => pair.Value));

    public static string WithMonth(string path, DateOnly month, IReadOnlyDictionary<string, string?>? context = null)
    {
        var parameters = new Dictionary<string, string?> { ["month"] = month.ToString("yyyy-MM") };
        if (context is not null)
            foreach (var pair in context) if (pair.Key != "month") parameters[pair.Key] = pair.Value;
        return Link(path, parameters);
    }
}
