using System.IO;
using System.Collections.ObjectModel;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StudioHub;

public partial class MainWindow
{
    private string[] PickFiles(string title)
    {
        var picker = new OpenFileDialog { Title = title, Multiselect = true };
        return picker.ShowDialog(this) == true ? picker.FileNames : [];
    }

    private string? PickFolder(string title)
    {
        var picker = new OpenFolderDialog { Title = title };
        return picker.ShowDialog(this) == true ? picker.FolderName : null;
    }

    private void PickSources(ICollection<CheckupSource>? draft, string title, bool folder)
    {
        if (draft == null) return;
        string[] paths = folder ? (PickFolder(title) is string path ? [path] : []) : PickFiles(title);
        foreach (var item in paths)
            if (!draft.Any(source => string.Equals(source.Path, item, StringComparison.OrdinalIgnoreCase)))
                draft.Add(new CheckupSource(item, folder));
    }

    private static void RemoveSource(ListBox list)
    {
        if (list.SelectedItem is CheckupSource source && list.ItemsSource is ICollection<CheckupSource> sources)
            sources.Remove(source);
    }

    private void PickAttachments(string title, Func<ObservableCollection<BriefAttachment>> target, Action? refresh = null, string? label = null)
    {
        var paths = PickFiles(title);
        if (paths.Length == 0) return;
        TryAction(() =>
        {
            AttachFiles(target(), paths);
            refresh?.Invoke();
            return label == null ? "" : $"{paths.Length} {label} file(s) added.";
        });
    }

    private static BriefAttachment AddArchive(ObservableCollection<BriefAttachment> files, string path)
    {
        var attachment = BriefFolder.Archive(path, RemainingAttachmentBytes(files));
        files.Add(attachment);
        return attachment;
    }


    private static void AttachFiles(ObservableCollection<BriefAttachment> attachments, IEnumerable<string> paths)
    {
        var selected = new List<BriefAttachment>();
        long remaining = RemainingAttachmentBytes(attachments);
        foreach (string path in paths)
        {
            using var source = File.OpenRead(path);
            if (source.Length > remaining)
                throw new ArgumentException("The files exceed the remaining space in the 10 MB attachment limit.");

            var bytes = new byte[(int)source.Length];
            source.ReadExactly(bytes);
            remaining -= bytes.Length;
            selected.Add(new BriefAttachment(Path.GetFileName(path), bytes));
        }

        foreach (var file in selected)
            attachments.Add(file);
    }

    private static long RemainingAttachmentBytes(IEnumerable<BriefAttachment> attachments) =>
        DemoStore.AttachmentLimit - attachments.Sum(file => (long)file.Content.Length);
}
