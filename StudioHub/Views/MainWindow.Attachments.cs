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
            AttachFiles(target(), paths,store.Connected);
            refresh?.Invoke();
            return label == null ? "" : $"{paths.Length} {label} file(s) added.";
        });
    }

    private async void AttachArchive(ObservableCollection<BriefAttachment> files,string path,Action? refresh=null)
    {
        if(!store.Connected)
        {
            TryAction(()=>{
                var attachment=AddArchive(files,path);
                refresh?.Invoke();
                return $"Added {attachment.Name}.";
            });
            return;
        }
        await RunPackageOperation("Preparing folder…",()=>store.StageArchive(path),attachment=>{
            files.Add(attachment);
            refresh?.Invoke();
            StatusText.Text=$"Added {attachment.Name}.";
        });
    }

    private BriefAttachment AddArchive(ObservableCollection<BriefAttachment> files, string path)
    {
        var attachment = store.Connected ? store.StageArchive(path) : BriefFolder.Archive(path, RemainingAttachmentBytes(files));
        files.Add(attachment);
        return attachment;
    }


    private static void AttachFiles(ObservableCollection<BriefAttachment> attachments, IEnumerable<string> paths,bool shared=false)
    {
        var selected = new List<BriefAttachment>();
        long remaining = RemainingAttachmentBytes(attachments);
        foreach (string path in paths)
        {
            if(shared)
            {
                var info=new FileInfo(path);
                long size=info.Length;
                var stamp=info.LastWriteTimeUtc;
                if(size>Briefcase.Central.FileSpec.Limit)throw new ArgumentException("Select a file up to 256 GB.");
                selected.Add(new(info.Name,size,()=>{
                    info.Refresh();
                    return info.Exists && info.Length==size && info.LastWriteTimeUtc==stamp ? path :
                        throw new IOException("Source changed. Attach the file again.");
                }));
                continue;
            }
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
        DemoStore.AttachmentLimit - attachments.Sum(file => file.Length);
}
