using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace StudioHub;

internal sealed record FieldChange(string Field, string? Before, string? After)
{
    public string BeforeLabel => Display(Before);
    public string AfterLabel => Display(After);
    private static string Display(string? value) => value switch { null => "—", "" => "(empty)", _ => value };
}

internal sealed partial class DemoStore
{
    // Compare the persisted properties only. Derived labels and credential objects
    // must never become part of the audit trail.
    private FieldChange[] Changes(object? before, object? after, string root = "")
    {
        var results = new List<FieldChange>();
        Visit(root, before, after);
        return results.ToArray();

        void Visit(string path, object? left, object? right)
        {
            if (ReferenceEquals(left, right)) return;
            var value = left ?? right!;
            if (value is MemberAccess or TeamAccess) return;
            if (value is string || value.GetType().IsValueType || value is byte[])
            {
                if (!Equals(left, right))
                {
                    var oldValue = FormatValue(left);
                    var newValue = FormatValue(right);
                    if (oldValue != newValue) results.Add(new(path, oldValue, newValue));
                }
                return;
            }

            if (value is BriefAttachment)
            {
                string? Fingerprint(BriefAttachment? file)
                {
                    if(file==null)return null;
                    return $"{file.Length:N0} bytes · SHA-256 {file.Digest()}";
                }
                Visit(path+" · Name",(left as BriefAttachment)?.Name,(right as BriefAttachment)?.Name);
                Visit(path+" · File fingerprint",Fingerprint(left as BriefAttachment),Fingerprint(right as BriefAttachment));
                return;
            }
            if (value is IEnumerable)
            {
                var oldItems = (left as IEnumerable)?.Cast<object?>().ToArray() ?? [];
                var newItems = (right as IEnumerable)?.Cast<object?>().ToArray() ?? [];
                var sample = oldItems.Concat(newItems).FirstOrDefault(item => item != null);
                if (sample == null) return;
                if (sample is string)
                {
                    var oldText = string.Join(Environment.NewLine, oldItems.Select(FormatValue));
                    var newText = string.Join(Environment.NewLine, newItems.Select(FormatValue));
                    if (oldText != newText) results.Add(new(path, oldItems.Length == 0 ? null : oldText, newItems.Length == 0 ? null : newText));
                    return;
                }

                // Match records by their stable identity even when a list is sorted again.
                var type = sample.GetType();
                var key = type.GetProperty("Id") ?? type.GetProperty("Version") ?? type.GetProperty("PersonId") ?? type.GetProperty("Name");
                if (key != null && oldItems.Concat(newItems).All(item => item != null && key.GetValue(item) != null)
                    && oldItems.DistinctBy(item => key.GetValue(item)).Count() == oldItems.Length
                    && newItems.DistinctBy(item => key.GetValue(item)).Count() == newItems.Length)
                {
                    var oldMap = oldItems.ToDictionary(item => key.GetValue(item)!);
                    var newMap = newItems.ToDictionary(item => key.GetValue(item)!);
                    foreach (var id in oldMap.Keys.Union(newMap.Keys))
                    {
                        oldMap.TryGetValue(id, out var oldItem);
                        newMap.TryGetValue(id, out var newItem);
                        var current = newItem ?? oldItem!;
                        var label = type.GetProperty("Title")?.GetValue(current) ?? type.GetProperty("Name")?.GetValue(current)
                            ?? type.GetProperty("Number")?.GetValue(current) ?? (id is Guid ? $"#{Array.IndexOf(newItem != null ? newItems : oldItems, current) + 1}" : id);
                        Visit($"{path} · {label}", oldItem, newItem);
                    }
                }
                else
                    for (int i = 0; i < Math.Max(oldItems.Length, newItems.Length); i++)
                        Visit($"{path} #{i + 1}", oldItems.ElementAtOrDefault(i), newItems.ElementAtOrDefault(i));
                return;
            }

            foreach (var field in value.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!field.CanRead || !field.CanWrite || field.GetIndexParameters().Length != 0 ||
                    field.Name is "Password" or "PasswordHash" or "Salt" or "Token" or "ApiKey") continue;
                var label = Regex.Replace(field.Name, "(?<=[a-z])([A-Z])", " $1");
                Visit(path.Length == 0 ? label : $"{path} · {label}",
                    left == null ? null : field.GetValue(left), right == null ? null : field.GetValue(right));
            }
        }
    }

    private string? FormatValue(object? value) => value switch
    {
        null => null,
        DateOnly day => day.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
        DateTimeOffset instant => InCairo(instant).ToString("dd MMM yyyy, h:mm:ss.fff tt", CultureInfo.InvariantCulture),
        DateTime time => time.ToString("dd MMM yyyy, h:mm:ss.fff tt", CultureInfo.InvariantCulture),
        TimeOnly clock => clock.ToString("h:mm tt", CultureInfo.InvariantCulture),
        byte[] bytes => $"{bytes.Length:N0} bytes · SHA-256 {Convert.ToHexString(SHA256.HashData(bytes))}",
        bool flag => flag ? "Yes" : "No",
        string id when id.StartsWith("person-", StringComparison.Ordinal) && access.Members.Any(m => m.Account.PersonId == id)
            => $"{ActivityName(id)} ({id})",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)
    };
}
