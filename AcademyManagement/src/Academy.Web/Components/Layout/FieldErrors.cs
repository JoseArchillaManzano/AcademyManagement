namespace Academy.Web.Components.Layout;

public sealed class FieldErrors
{
    private readonly Dictionary<string, string> messages = [];
    public bool Any => messages.Count > 0;
    public void Add(string field, string message) => messages[field] = message;
    public void Clear(string field) => messages.Remove(field);
    public void Clear() => messages.Clear();
    public string? Get(string field) => messages.GetValueOrDefault(field);

    public Dictionary<string, object>? Attributes(string field) => messages.ContainsKey(field)
        ? new() { ["aria-invalid"] = "true", ["aria-describedby"] = MessageId(field) }
        : null;

    public static string MessageId(string field) => $"error-{field}";
}
