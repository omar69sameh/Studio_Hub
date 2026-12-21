using System.Globalization;
using System.Text.RegularExpressions;

namespace StudioHub;

// A change to a rectangular stand footprint. Never derive area from a height or an image.
internal sealed record FootprintRevision(decimal Width, decimal Depth, decimal NewWidth, decimal NewDepth)
{
    private const string Number = @"(?<![\d.,])\d{1,8}(?:[.,]\d{1,6})?";
    private const string Unit = @"(?:mm|cm|metres?|meters?|m)";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Pair = new(
        $@"(?<w>{Number})\s*(?<wu>{Unit})?\s*[x×*]\s*(?<d>{Number})\s*(?<du>{Unit})\b", Options);
    private static readonly Regex Axis = new(
        $@"\b(?<axis>width|depth|length)\s*(?:is\s+|[:=-]\s*)?(?<n>{Number})\s*(?<u>{Unit})\b", Options);
    private static readonly Regex Area = new(
        $@"(?<area>{Number})\s*(?:m²|m2|sqm|sq\.?\s*m|square\s+met(?:er|re)s?)(?!\w)", Options);
    private static readonly Regex OtherObject = new(
        @"\b(zone\s+\w+|lounge|kiosk|counter|desk|banner|screen|storage|signage|wall|door|room|stage|panel|aisle|entrance)\b", Options);
    private static readonly Regex NonRectangle = new(
        @"\b(circular|circle|diameter|radius|triangular|irregular|l[- ]shaped|oval|trapezoid)\b", Options);

    private static decimal Read(string value, string unit)
    {
        var scale = unit.ToLowerInvariant() switch { "mm" => 1000m, "cm" => 100m, _ => 1m };
        string normalized = scale == 1000 && Regex.IsMatch(value, @"^[1-9]\d*,\d{3}$")
            ? value.Replace(",", "") : value.Replace(',', '.');
        return decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            ? number / scale : 0;
    }

    private static (decimal W, decimal D) ParsePair(Match m)
    {
        var du = m.Groups["du"].Value;
        return (Read(m.Groups["w"].Value, m.Groups["wu"].Success ? m.Groups["wu"].Value : du),
            Read(m.Groups["d"].Value, du));
    }

    private static bool Related(string text, Match m)
    {
        int start = m.Index == 0 ? 0 : text.LastIndexOfAny(['\n',';','.'], m.Index - 1) + 1;
        var before = text[start..m.Index];
        if (OtherObject.IsMatch(before) || NonRectangle.IsMatch(before) ||
            Regex.IsMatch(before, @"\d\s*(?:mm|cm|m)?\s*[x×*]\s*$", Options)) return false;
        var end = m.Index + m.Length;
        var after = text[end..Math.Min(end + 40, text.Length)];
        return !Regex.IsMatch(after, @"^\s*(?:[x×*]\s*\d|(?:high|height|wide\s+by\s+high)\b)", Options)
            && !OtherObject.IsMatch(after.TrimStart().Split(' ', '\n', ',', '.', ')')[0]);
    }

    private static (decimal? W, decimal? D, bool Ambiguous) ReadSides(string text)
    {
        var sizes = Pair.Matches(text).Where(m => Related(text,m)).Select(ParsePair).Distinct().ToArray();
        var axes = Axis.Matches(text).Where(m => Related(text,m)).ToArray();
        decimal[] Values(bool width) => axes.Where(m => m.Groups["axis"].Value.Equals("width", StringComparison.OrdinalIgnoreCase) == width)
            .Select(m => Read(m.Groups["n"].Value, m.Groups["u"].Value))
            .Concat(sizes.Select(s => width ? s.W : s.D)).Distinct().ToArray();
        var widths = Values(true);
        var depths = Values(false);
        return (widths.Length == 1 ? widths[0] : null, depths.Length == 1 ? depths[0] : null,
            widths.Length > 1 || depths.Length > 1);
    }

    internal static FootprintRevision? Compare(string current, string revised, string? original = null)
    {
        var old = ReadSides(current);
        if (old is (null, null, false) && original != null) old = ReadSides(original);
        var next = ReadSides(revised);
        if (old.Ambiguous || next.Ambiguous || old.W is not decimal w || old.D is not decimal d ||
            next is (null, null, _) || NonRectangle.IsMatch(revised)) return null;
        var nw = next.W ?? w;
        var nd = next.D ?? d;
        if (w <= 0 || d <= 0 || nw <= 0 || nd <= 0 || (w == nw && d == nd)) return null;
        return new(w, d, nw, nd);
    }

    private static string Format(decimal value) => value.ToString("0.############", CultureInfo.InvariantCulture);
    internal string Dimensions => $"{Format(NewWidth)} m × {Format(NewDepth)} m";
    internal string SizeChange => $"Dimensions: {Format(Width)} m × {Format(Depth)} m → {Dimensions}";
    internal string AreaChange => $"Footprint area: {Format(Width * Depth)} m² → {Format(NewWidth * NewDepth)} m²";

    internal bool ConflictingArea(string revised) => Area.Matches(revised).Any(m =>
        Related(revised,m) && Read(m.Groups["area"].Value,"m") != NewWidth * NewDepth);

    internal string Apply(string text)
    {
        var dimensions = Pair.Replace(text, m => Related(text,m) && ParsePair(m) == (Width, Depth) ? Dimensions : m.Value);
        var sides = Axis.Replace(dimensions, m =>
        {
            bool width = m.Groups["axis"].Value.Equals("width", StringComparison.OrdinalIgnoreCase);
            decimal side = Read(m.Groups["n"].Value, m.Groups["u"].Value);
            if (!Related(dimensions,m) || side != (width ? Width : Depth)) return m.Value;
            return m.Groups["axis"].Value + " " + Format(width ? NewWidth : NewDepth) + " m";
        });
        bool found = false;
        var updated = Area.Replace(sides, m =>
        {
            if (!Related(sides,m) || Read(m.Groups["area"].Value,"m") != Width * Depth) return m.Value;
            found = true;
            return Format(NewWidth * NewDepth) + " m²";
        });
        if (sides == text) updated = $"Dimensions: {Dimensions}\r\n{updated}";
        return found ? updated : $"Footprint area: {Format(NewWidth * NewDepth)} m²\r\n{updated}";
    }
}
