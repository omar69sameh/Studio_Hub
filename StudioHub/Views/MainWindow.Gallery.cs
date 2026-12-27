using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Automation;

namespace StudioHub;

public partial class MainWindow
{
    private Project[] catalog = [];
    private Project[] matches = [];
    private bool updatingFilters;
    private int galleryPage;
    private const int PageSize = 12;

    private void UpdateCatalog(Project[] projects, string? projectId)
    {
        catalog = projects;
        if (!account.Can(P.Projects)) return;
        updatingFilters = true;
        void Choices(ComboBox box, string all, Func<Project, string> get)
        {
            var previous = box.SelectedItem as string;
            var values = projects.Select(get).Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.CurrentCultureIgnoreCase).Prepend(all).ToArray();
            box.ItemsSource = values;
            box.SelectedIndex = Math.Max(0, Array.IndexOf(values, previous));
        }
        Choices(StatusFilter, "All statuses", HomeStatus);
        Choices(AgencyFilter, "All agencies", p => p.ClientLabel);
        Choices(DesignerFilter, "All designers", p => p.LeadLabel);
        updatingFilters = false;
        ApplyCatalog(projectId);
    }

    private void FilterProjects(object sender, RoutedEventArgs e)
    {
        if (!updatingFilters && IsInitialized && account.Can(P.Projects))
        {
            galleryPage = 0;
            ApplyCatalog((ProjectsGrid.SelectedItem as Project)?.Id, false);
        }
    }

    private void ApplyCatalog(string? selected, bool reveal = true)
    {
        var query = ProjectSearch.Text.Trim();
        bool Pass(ComboBox box, string label) => box.SelectedIndex <= 0 ||
            string.Equals(box.SelectedItem as string, label, StringComparison.OrdinalIgnoreCase);
        var today = DemoStore.CairoToday();
        var visible = catalog.Where(p => p.InDefaultProjectView(today)).ToArray();
        var source = query.Length == 0 ? visible : catalog;
        matches = source.Where(p => Pass(StatusFilter, HomeStatus(p)) && Pass(AgencyFilter, p.ClientLabel)
            && Pass(DesignerFilter, p.LeadLabel) && (query.Length == 0 ||
            $"{p.Title} {p.Id} {p.ClientLabel} {p.LeadLabel} {p.Region}".Contains(query, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        if (reveal && selected != null && matches.All(p => p.Id != selected) && catalog.Any(p => p.Id == selected))
        {
            updatingFilters = true;
            ProjectSearch.Clear();
            StatusFilter.SelectedIndex = AgencyFilter.SelectedIndex = DesignerFilter.SelectedIndex = 0;
            updatingFilters = false;
            // Direct links (including Ctrl+K) may open a hidden delivery without restoring the entire archive.
            matches = visible.Any(p => p.Id == selected) ? visible : catalog.Where(p => p.Id == selected).ToArray();
            source = matches;
        }
        ProjectsGrid.ItemsSource = matches;
        ProjectsGrid.SelectedItem = matches.FirstOrDefault(p => p.Id == selected) ?? matches.FirstOrDefault();
        ProjectsTotals.Text = matches.Length == source.Length ? ProjectTotals(matches) : $"{matches.Length} of {source.Length} projects";
        DrawGallery();
    }

    private void ChangeProjectMode(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) SetProjectFocus(false);
    }

    private void ResizeGallery(object sender, SizeChangedEventArgs e) =>
        GalleryCards.Columns = e.NewSize.Width >= 990 ? 3 : 2;

    private void PageGallery(object sender, RoutedEventArgs e)
    {
        galleryPage += sender == GalleryNext ? 1 : -1;
        DrawGallery();
        PageScroll.ScrollToTop();
    }

    private void DrawGallery()
    {
        GalleryCards.Children.Clear();
        GalleryPager.Visibility = Visibility.Collapsed;
        if (!account.Can(P.Projects) || BrowserTools.Visibility != Visibility.Visible ||
            ProjectsPage.Visibility != Visibility.Visible) return;
        EmptyGallery.Visibility = VisibleWhen(matches.Length == 0);
        EmptyGallery.Text = catalog.Length == 0 ? "No projects yet." : "No matching projects. Try another search or filter.";
        if (GalleryMode.IsChecked != true) return;
        var pages = (matches.Length + PageSize - 1) / PageSize;
        galleryPage = Math.Clamp(galleryPage, 0, Math.Max(0, pages - 1));
        GalleryPager.Visibility = VisibleWhen(pages > 1);
        GalleryPrevious.IsEnabled = galleryPage > 0;
        GalleryNext.IsEnabled = galleryPage + 1 < pages;
        GalleryPageNumber.Text = $"{galleryPage + 1} of {pages}";
        foreach (var project in matches.Skip(galleryPage * PageSize).Take(PageSize))
        {
            var tone = project.DeliveredOn != null ? "Mint" :
                project.FinalSubmissions?.LastOrDefault() is { Decision: null } ? "Peach" :
                project.Lead == null ? "Sky" : "Lilac";
            var tile = new Button { Style = (Style)FindResource("GalleryTile"), DataContext = project,
                Content = HomeStatus(project), Tag = FindResource("Link" + tone), ToolTip = project.Title };
            AutomationProperties.SetName(tile, $"Open {project.Title}");
            AutomationProperties.SetAutomationId(tile, $"Gallery-{project.Id}");
            tile.Click += (_, _) =>
            {
                ProjectsGrid.SelectedItem = project;
                ProjectDetailsSection.IsSelected = true;
                SetProjectFocus(true);
            };
            if (!CanRequestFor(project) && !CanUpdateBrief) GalleryCards.Children.Add(tile);
            else
            {
                var host = new Grid();
                host.Children.Add(tile);
                if (CanUpdateBrief)
                {
                    var update = new Button { Content = "Update brief", Style = (Style)FindResource("Mint"),
                        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                        Margin = new Thickness(22), Height = 38 };
                    AutomationProperties.SetAutomationId(update, $"UpdateBrief-{project.Id}");
                    update.Click += (_, _) => UpdateBrief(project);
                    host.Children.Add(update);
                }
                var shortcut = new Button
                {
                    Content = "\uE823", FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    Style = (Style)FindResource("Mint"), ToolTip = "Request checkpoint",
                    Width = 38, Height = 38, Padding = new Thickness(0), Margin = new Thickness(22),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top
                };
                AutomationProperties.SetName(shortcut, "Request checkpoint for " + project.Title);
                void Reveal() => shortcut.Opacity = host.IsMouseOver || host.IsKeyboardFocusWithin ? 1 : 0;
                host.MouseEnter += (_, _) => Reveal();
                host.MouseLeave += (_, _) => Reveal();
                host.IsKeyboardFocusWithinChanged += (_, _) => Reveal();
                Reveal();
                shortcut.Click += (_, _) => RequestCheckpoint(project);
                if (CanRequestFor(project)) host.Children.Add(shortcut);
                GalleryCards.Children.Add(host);
            }
        }
    }

    private void LoadGalleryCover(object sender, RoutedEventArgs e)
    {
        if (sender is Border { DataContext: Project p } cover) PaintCover(cover, p, 510);
    }

    private readonly System.Threading.SemaphoreSlim imageSlots = new(2);
    private readonly Dictionary<Border, object> coverJobs = new();

    private static readonly BitmapImage Concepts = new(new Uri("pack://application:,,,/StudioHub;component/Brand/Concepts.png"));

    private static Brush Placeholder(Project project)
    {
        var index = 0;
        foreach (var c in project.Id) index = (31 * index + c) % 6;
        int w = Concepts.PixelWidth / 2, h = Concepts.PixelHeight / 3;
        var crop = new CroppedBitmap(Concepts, new Int32Rect(index % 2 * w + 2, index / 2 * h + 2, w - 4, h - 4));
        return new ImageBrush(crop) { Stretch = Stretch.UniformToFill };
    }

    private async void PaintCover(Border target, Project project, int width)
    {
        var token = new object();
        coverJobs[target] = token;
        target.Background = Placeholder(project);
        target.ToolTip = "Sample cover · No submitted render shown";
        TextBlock? label = null;
        if (width > 200)
        {
            if (target.Child is not Grid surface)
            {
                var child = target.Child;
                target.Child = null;
                surface = new Grid();
                if (child != null) surface.Children.Add(child);
                surface.Children.Add(new TextBlock
                {
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                    Background = new SolidColorBrush(Color.FromArgb(195, 15, 35, 32)), Foreground = Brushes.White,
                    Padding = new Thickness(9,4,9,4), Margin = new Thickness(12), FontSize = 12,
                    Text = "Sample cover", IsHitTestVisible = false
                });
                target.Child = surface;
            }
            label = (TextBlock)surface.Children[surface.Children.Count - 1];
            label.Visibility = Visibility.Visible;
        }
        var previewButton = target == ProjectCover ? ViewRender : target == SpotlightCover ? HomeRender :
            target == AssignmentCover ? DesignPreview : target == DirectionCover ? DirectionPreview : null;
        if (previewButton != null) { previewButton.Visibility = Visibility.Collapsed; previewButton.Content = "View render"; }
        var files = project.FinalSubmissions?.LastOrDefault()?.Files ?? [];
        bool current() => coverJobs.TryGetValue(target, out var latest) && latest == token;
        try
        {
            foreach (var file in files.Where(f => f.Previewable && System.IO.Path.GetExtension(f.Name).ToLowerInvariant()
                is ".jpg" or ".jpeg" or ".png").OrderByDescending(f => f.Name.Contains("render", StringComparison.OrdinalIgnoreCase)))
            {
                await imageSlots.WaitAsync();
                try
                {
                    if (!current()) return;
                    var preview = await Task.Run(() => BriefSourcePreview.LoadPicture(file.Content, width));
                    if (!current()) return;
                    target.Background = new ImageBrush(preview) { Stretch = Stretch.UniformToFill };
                    target.ToolTip = file.Name;
                    if (label != null) label.Visibility = Visibility.Collapsed;
                    if (previewButton != null) previewButton.Visibility = Visibility.Visible;
                    return;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    System.Diagnostics.Debug.WriteLine(ex.Message);
                }
                finally { imageSlots.Release(); }
            }
            await imageSlots.WaitAsync();
            try
            {
                if (!current()) return;
                var source = await Task.Run(() => BriefCover.For(project));
                if (source == null || !current()) return;
                var picture = await Task.Run(() => BriefSourcePreview.LoadPicture(source.Bytes, width));
                if (!current()) return;
                target.Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
                target.ToolTip = "Brief image · " + source.Source;
                if (label != null) label.Visibility = Visibility.Collapsed;
                if (previewButton != null)
                {
                    previewButton.Content = "View brief image";
                    previewButton.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                System.Diagnostics.Debug.WriteLine(ex.Message);
            }
            finally
            {
                imageSlots.Release();
            }
        }
        finally { if (current()) coverJobs.Remove(target); }
    }

    private void PreviewRender(object sender, RoutedEventArgs e)
    {
        var cover = sender == HomeRender ? SpotlightCover : sender == DesignPreview ? AssignmentCover :
            sender == DirectionPreview ? DirectionCover : ProjectCover;
        if (cover.Background is not ImageBrush brush) return;
        new Window { Owner = this, Title = cover.ToolTip as string ?? "Render", Width = ActualWidth * .85, Height = ActualHeight * .85,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Brushes.Black,
            Content = new Image { Source = brush.ImageSource, Stretch = Stretch.Uniform } }.ShowDialog();
    }

    private void ShowProgress(Project p)
    {
        ProjectProgress.Children.Clear();
        var last = p.FinalSubmissions?.LastOrDefault();
        var stage = p.DeliveredOn != null || last?.Decision == ReviewDecision.Approved ? 4 :
            last is { Decision: null } ? 3 : p.Lead != null ? 2 : p.Routing?.LeadId != null ? 1 : 0;
        string[] labels = ["Brief", "Assigned", "Design", "Review", "Approved"];
        if (last?.Decision == ReviewDecision.ChangesRequested) labels[2] = "Revision";
        if (p.DeliveredOn != null) labels[4] = p.Status;
        for (var i = 0; i < labels.Length; i++)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            panel.Children.Add(new Border { CornerRadius = new CornerRadius(16), Width = 30, Height = 30,
                Background = (Brush)FindResource(i < stage ? "LinkMint" : i == stage ? "Accent" : "Line"),
                Child = new TextBlock { Text = i < stage ? "✓" : (i+1).ToString(), Foreground = i == stage ? Brushes.White : (Brush)FindResource("Ink"),
                    FontFamily = new FontFamily("Segoe UI"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center } });
            panel.Children.Add(new TextBlock { Text = labels[i], Margin = new Thickness(8,0,0,0),
                FontWeight = i == stage ? FontWeights.Bold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center });
            ProjectProgress.Children.Add(new Border { Child = panel, BorderThickness = new Thickness(0,0,0,2),
                Padding = new Thickness(0,0,0,9), BorderBrush = (Brush)FindResource(i <= stage ? "Accent" : "Line") });
        }
    }
}
