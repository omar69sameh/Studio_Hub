using System.Text.RegularExpressions;

namespace StudioHub;

// Accumulate evidence while streaming pages. A batch cannot decide what is absent from the whole brief.
internal sealed class BriefCompleteness
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Footprint = new(
        @"(?im)^[^\S\r\n]*(?:[•*-]\s*)?(?:(?:stand|booth|pavilion|exhibition|ground|island plot|plot)\s+)?(?:size|dimensions|footprint(?:\s*&\s*configuration)?|stand|booth|الأبعاد|أبعاد الجناح|الجناح)\s*[:=-]?\s*\d+(?:[.,]\d+)?\s*(?:mm|cm|m|ft|متر|م|سم|مم)?\s*(?:W(?:ide)?\s*)?[x×*]\s*\d+(?:[.,]\d+)?\s*(?:mm|cm|m|ft|متر|م|سم|مم)\b", Options);
    private static readonly Regex Circular = new(
        @"(?im)^\s*(?:circular\s+)?footprint\s*[:=-]?\s*\d+(?:[.,]\d+)?\s*(?:mm|cm|m|ft)\s+(?:outer\s+)?diameter\b", Options);
    private static readonly Regex Milestones = new(
        @"(?im)^\s*(?:\d+[.)]\s*)?deliverables\s*&\s*project milestones\s+phase\s+required deliverable\s+schedule\s+[^\r\n]{0,100}\b(?:renders?|drawings?|floor plans?|models?|videos?)\b", Options);
    private static readonly Regex Outputs = new(
        @"(?im)^\s*(?:\d+[.)]\s*)?(?:deliverables|المخرجات|التسليمات)\s*[:=-]?\s*(?:[•*-]\s*)?(?:\d+\s*)?(?:renders?|drawings?|plans?|models?|videos?|images?|floor\s*plans?|concepts?|layouts?|presentations?|3d|2d|صور|رسومات|مخططات|تصميم|فيديو)\b", Options);
    private bool dimensions, deliverables;
    private int arabicLetters, otherLetters;
    internal bool DeadlineMentioned { get; set; }

    internal void Observe(string text)
    {
        foreach (char c in text)
        {
            if (!char.IsLetter(c)) continue;
            if (c is >= '\u0600' and <= '\u06ff') arabicLetters++;
            else otherLetters++;
        }
        dimensions |= Footprint.IsMatch(text) || Circular.IsMatch(text);
        deliverables |= Outputs.IsMatch(text) || Milestones.IsMatch(text);
    }

    internal IEnumerable<string> Reconcile(IEnumerable<string> suggestions, bool includeChecklist)
    {
        // Only merge whole-field questions. A render deadline or a door dimension is a separate requirement.
        foreach (var suggestion in suggestions)
        {
            if (string.IsNullOrWhiteSpace(suggestion)) continue;
            string key = suggestion.Trim().TrimEnd('.', '?', '؟', '!');
            key = Regex.Replace(key, @"^(?:(?:please |what is |what are |when is |confirm |provide |missing |the |ما هي |ما هو |متى |يرجى تحديد )+)", "", Options);
            key = Regex.Replace(key, @"\s+(?:(?:is |are )?(?:missing|not specified|not provided|unknown)|غير محدد[ة]?)$", "", Options);
            bool? present = key.ToLowerInvariant() switch
            {
                "dimensions" or "stand dimensions" or "booth size" or "booth dimensions" or "plot dimensions" or "footprint" or "الأبعاد" or "أبعاد الجناح" => dimensions,
                "deliverables" or "required deliverables" or "المخرجات" or "التسليمات" => deliverables,
                "deadline" or "final deadline" or "final submission date" or "final submission deadline" or "موعد التسليم النهائي" => DeadlineMentioned,
                _ => null
            };
            if (present == null || (!present.Value && !includeChecklist)) yield return suggestion;
        }
        if (!includeChecklist) yield break;
        bool arabic = arabicLetters > otherLetters;
        if (!dimensions) yield return arabic ? "تأكد من أبعاد الجناح إن كانت مطلوبة." : "Confirm the footprint or mark it as not applicable.";
        if (!deliverables) yield return arabic ? "تأكد من المخرجات المطلوبة." : "Confirm the required deliverables.";
        if (!DeadlineMentioned) yield return arabic ? "تأكد من موعد التسليم النهائي." : "Confirm the final submission date.";
    }
}
