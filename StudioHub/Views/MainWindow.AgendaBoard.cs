using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace StudioHub;

public partial class MainWindow
{
    private MyDayItem[] agendaItems = [];

    private (MyDayItem Item, string? Previous)? lastMove;

    private void MoveBoardCard(MyDayItem item, string? lane, bool undo = false)
    {
        try
        {
            bool projectCard = item.Activity == "Deadline";
            bool completing = projectCard && lane == DemoStore.CompletedLane;
            if (completing)
            {
                if (account.Role != DemoRole.Admin || !account.Can(P.ReviewFinal))
                    throw new ArgumentException("Admin final review access is required.");
                if (MessageBox.Show(this, $"Mark {item.ProjectTitle} completed today without final approval?\n\nThis records delivery in reports. No submission will be approved.",
                    "Complete project", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
            }
            DemoStore.ProposalTerms? terms = null;
            DateOnly? deadline = null;
            string? designer = null;
            if (projectCard && (DemoStore.InProgress(lane) || completing))
            {
                var project = store.Projects.Single(p => p.Id == item.ProjectId);
                if ((project.Lead == null || !completing && (project.Due == null || project.Approval == null)) &&
                    !ConfirmBoardAssignment(project, completing, out terms, out deadline, out designer)) return;
            }
            var previous = store.SetBoardLane(account, item, lane, completing, terms, deadline, designer);
            lastMove = undo ? null : (item, previous);
            LoadMyDay();
            if (projectCard)
            {
                if (account.Can(P.Projects) || account.Can(P.Assign)) RefreshAssignmentProjects(item.ProjectId);
                if (account.Can(P.Work)) LoadDesignerProjects(item.ProjectId);
                if (account.CanViewFinance) LoadAccountingProjects(item.ProjectId);
            }
            BoardMessage.Text = undo ? "Move undone." : $"{item.ProjectTitle} · {item.Task} → {lane}";
        }
        catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or UnauthorizedAccessException)
        {
            BoardMessage.Text = ex.Message;
        }
        BoardTools.Visibility = Visibility.Visible;
        BoardUndo.Visibility = VisibleWhen(lastMove != null);
    }

    private void UndoBoardMove(object sender, RoutedEventArgs e)
    {
        if (lastMove is { } move) MoveBoardCard(move.Item, move.Previous, true);
    }

    private void SwitchAgendaView(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) LoadMyDay();
    }

    private void DisplayAgenda()
    {
        bool board = AgendaBoardMode.IsChecked == true;
        BoardTools.Visibility = VisibleWhen(board && lastMove != null);
        int count = agendaItems.Select(i => i.ProjectId).Distinct().Count();
        AgendaMoveHint.Text = $"{count} {(count == 1 ? "project" : "projects")} · {agendaItems.Length} {(agendaItems.Length == 1 ? "card" : "cards")}    " +
            "Drag a project to change its status. Other cards move independently. Right-click to reschedule.";
        MyDayGrid.Visibility = VisibleWhen(!board && agendaItems.Length > 0);
        OpenMyDayButton.Visibility = VisibleWhen(!board && MyDayGrid.SelectedItem is MyDayItem);
        AgendaBoard.Visibility = VisibleWhen(board);
        AgendaMoveHint.Visibility = VisibleWhen(board && agendaItems.Any(i => DemoStore.CanMoveCard(account, i)));
        AgendaBoard.Children.Clear();
        if (!board) return;
        var lanes = new[] {
            (DemoStore.ProjectsLane, "#CFF1E6", "#006555"),
            (DemoStore.VariationsLane, "#EAE3FB", "#634394"),
            (DemoStore.HoldLane, "#FFE4C8", "#883911"),
            (DemoStore.CompletedLane, "#DFEBFC", "#32588D")
        };
        var today = DemoStore.CairoToday();
        var projects = store.Projects.ToDictionary(p => p.Id);
        var groups = agendaItems.ToLookup(i => DemoStore.BoardLane(projects[i.ProjectId], i, today));
        foreach (var (name, tint, ink) in lanes)
        {
            var items = groups[name].OrderBy(i => i.Due).ThenBy(i => i.Time ?? TimeOnly.MaxValue).ToArray();
            var column = new StackPanel { Margin = new Thickness(6,0,6,14), Tag = name };
            column.MinHeight = 250;
            var tintBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(tint));
            var heading = new DockPanel { Margin = new Thickness(13,9,13,9) };
            var color = new SolidColorBrush((Color)ColorConverter.ConvertFromString(ink));
            heading.Children.Add(new TextBlock { Text = items.Length.ToString(), Foreground = color,
                FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right });
            DockPanel.SetDock(heading.Children[0], Dock.Right);
            heading.Children.Add(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, Foreground = color, FontWeight = FontWeights.Bold });
            column.Children.Add(new Border { Child = heading, Background = tintBrush,
                CornerRadius = new CornerRadius(13), Margin = new Thickness(0,0,0,10) });
            var cards = new WrapPanel();
            column.Children.Add(cards);
            if (items.Length == 0)
                cards.Children.Add(Caption("No cards"));
            foreach (var item in items)
            {
                var people = string.Join(", ", item.FilterPeople.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
                if (people.Length == 0) people = item.PersonName;
                var due = item.Undated ? "No deadline" : item.Due.ToString("ddd, d MMM", CultureInfo.InvariantCulture);
                if (item.Time is TimeOnly time) due = (due + "  ·  ") + time.ToString("h:mm tt", CultureInfo.InvariantCulture);
                var card = new Button {
                    Style = (Style)FindResource("AgendaTask"),
                    Content = new { item.ProjectTitle, item.Task, item.Activity, item.Agency, People = people,
                        Initial = string.IsNullOrWhiteSpace(people) ? "" : StringInfo.GetNextTextElement(people.Trim()).ToUpperInvariant(),
                        Due = due, Color = color, Tint = tintBrush },
                    ToolTip = $"{item.ProjectTitle} · {item.Agency}\n{item.Task}\n{item.DueLabel}\n{people}".Trim()
                };
                AutomationProperties.SetAutomationId(card, name + "-" + item.ProjectId + "-" + item.BoardKey);
                AutomationProperties.SetName(card, $"{item.ProjectTitle}, {item.Task}, {item.DueLabel}, {people}");
                EnableMove(card, item, column);
                card.Click += (_,_) => OpenAgendaItem(item);
                cards.Children.Add(card);
            }
            AgendaBoard.Children.Add(column);
        }
        ResizeAgenda();
    }

    private void AgendaWidthChanged(object sender, SizeChangedEventArgs e) => ResizeAgenda();

    private void ResizeAgenda()
    {
        int count = AgendaBoard.Children.Count;
        if (count == 0 || AgendaBoard.ActualWidth <= 0) return;
        int columns = count == 4 && AgendaBoard.ActualWidth < 1010 ? 2 : count;
        AgendaBoard.Columns = columns;
        double width = Math.Max(1, AgendaBoard.ActualWidth / columns - 12);
        foreach (StackPanel column in AgendaBoard.Children)
        {
            var cards = (WrapPanel)column.Children[1];
            cards.ItemWidth = width / (count == 1 ? Math.Clamp((int)(width / 285),1,4) : 1);
        }
    }
}
