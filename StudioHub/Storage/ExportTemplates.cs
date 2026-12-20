using System.IO;

namespace StudioHub;

internal static class ExportTemplates
{
    internal static Stream Open(string file) => typeof(ExportTemplates).Assembly.GetManifestResourceStream($"StudioHub.Templates.{file}.xml")
        ?? throw new IOException($"Missing export template {file}.");
}
