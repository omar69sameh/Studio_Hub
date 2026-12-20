using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace StudioHub;

public partial class MainWindow
{
    private MyDayItem[] agendaItems = [];

    private DateOnly weekStart = StartOfWeek(DemoStore.CairoToday());
    private (MyDayItem Updated, DateOnly Original)? lastMove;
    private static DateOnly StartOfWeek(DateOnly day) => day.AddDays(-(int)day.DayOfWeek);

    private void BrowseWeek(object sender, RoutedEventArgs e)
    {
        weekStart = sender == WeekToday ? StartOfWeek(DemoStore.CairoToday()) :
            weekStart.AddDays(sender == WeekBack ? -7 : 7);
        if (AgendaCalendarToggle.IsChecked == true)
            AgendaCalendar.SelectedDate = weekStart.ToDateTime(TimeOnly.MinValue);
        LoadMyDay();
    }

    private void MoveToDay(MyDayItem item, DateOnly day, bool undo = false)
    {
        if (day == item.Due) return;
        try
        {
            store.Reschedule(account, item, day, item.Time);
            bool reversible = DemoStore.ValidAgendaSlot(item, item.Due, item.Time);
            lastMove = undo || !reversible ? null : (item with { Due = day }, item.Due);
            LoadMyDay();
            WeekMessage.Text = $"{item.ProjectTitle} · {item.Task} → {day.ToString("ddd, d MMM", CultureInfo.InvariantCulture)}";
        }
        catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or UnauthorizedAccessException)
        {
            WeekMessage.Text = ex.Message;
        }
        WeekUndo.Visibility = VisibleWhen(lastMove != null);
    }

    private void UndoWeekMove(object sender, RoutedEventArgs e)
    {
        if (lastMove is { } move) MoveToDay(move.Updated, move.Original, true);
    }

    private void SwitchAgendaView(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender == AgendaWeekMode && AgendaCalendarToggle.IsChecked == true && AgendaCalendar.SelectedDate is DateTime date)
            weekStart = StartOfWeek(DateOnly.FromDateTime(date));
        LoadMyDay();
    }

    private void DisplayAgenda()
    {
        bool weekly = AgendaWeekMode.IsChecked == true;
        bool board = weekly || AgendaBoardMode.IsChecked == true;
        AgendaMoveHint.Text = weekly ? "Drop on a day to save immediately. Times stay the same."
            : "Drag a card to reschedule, or right-click to choose a date.";
        MyDayGrid.Visibility = VisibleWhen(!board && agendaItems.Length > 0);
        OpenMyDayButton.Visibility = VisibleWhen(!board && MyDayGrid.SelectedItem is MyDayItem);
        AgendaBoard.Visibility = VisibleWhen(weekly || board && agendaItems.Length > 0);
        AgendaMoveHint.Visibility = VisibleWhen(board && agendaItems.Any(i => DemoStore.CanReschedule(account, i)));
        AgendaBoard.Children.Clear();
        if (!board || !weekly && agendaItems.Length == 0) return;

        var lanes = new[] {
            ("Overdue", "#FCE4E0", "#A3372D"),
            ("Today", "#CFF1E6", "#006555"),
            ("This week", "#EAE3FB", "#634394"),
            ("Upcoming", "#DFEBFC", "#32588D")
        };
        bool all = AgendaCalendarToggle.IsChecked != true && AgendaPeriod.SelectedIndex <= 0;
        var today = DemoStore.CairoToday();
        if (weekly)
            lanes = Enumerable.Range(0,7).Select(i =>
            {
                var day = weekStart.AddDays(i);
                return (day.ToString("ddd d",CultureInfo.InvariantCulture),
                    day == today ? "#B8EEDF" : i >= 5 ? "#EAE3FB" : "#E5EDF4",
                    day == today ? "#006555" : i >= 5 ? "#634394" : "#32588D");
            }).ToArray();
        foreach (var (name, tint, ink) in lanes)
        {
            var date = weekStart.AddDays(AgendaBoard.Children.Count);
            var items = agendaItems.Where(i => weekly ? i.Due == date : i.When == name).OrderBy(i => i.Due)
                .ThenBy(i => i.Time ?? TimeOnly.MaxValue).ToArray();
            if (!weekly && !all && items.Length == 0) continue;
            var column = new StackPanel { Margin = new Thickness(6,0,6,14) };
            if (weekly)
            {
                if (date >= today) column.Tag = date;
                column.Background = new SolidColorBrush(Color.FromArgb(date == today ? (byte)20 : (byte)6,0,100,85));
            }
            else if (name != "Overdue" || !all) column.Tag = name;
            column.MinHeight = 250;
            var tintBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(tint));
            var heading = new DockPanel { Margin = new Thickness(13,9,13,9) };
            var color = new SolidColorBrush((Color)ColorConverter.ConvertFromString(ink));
            heading.Children.Add(new TextBlock { Text = items.Length.ToString(), Foreground = color,
                FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right });
            DockPanel.SetDock(heading.Children[0], Dock.Right);
            heading.Children.Add(new TextBlock { Text = (weekly && date != today ? "" : "●  ") + name, Foreground = color, FontWeight = FontWeights.Bold });
            column.Children.Add(new Border { Child = heading, Background = tintBrush,
                CornerRadius = new CornerRadius(13), Margin = new Thickness(0,0,0,10) });
            var cards = new WrapPanel();
            column.Children.Add(cards);
            if (!weekly && items.Length == 0)
                cards.Children.Add(Caption(name == "Overdue" ? "Nothing overdue" : "Nothing scheduled"));
            foreach (var item in items)
            {
                var people = string.Join(", ", item.FilterPeople.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
                if (people.Length == 0) people = item.PersonName;
                var due = weekly ? "All day" : item.Due.ToString("ddd, d MMM", CultureInfo.InvariantCulture);
                if (item.Time is TimeOnly time) due = (weekly ? "" : due + "  ·  ") + time.ToString("h:mm tt", CultureInfo.InvariantCulture);
                var card = new Button {
                    Style = (Style)FindResource("AgendaTask"),
                    Content = new { item.ProjectTitle, item.Task, item.Activity, item.Agency, People = people,
                        Initial = string.IsNullOrWhiteSpace(people) ? "" : StringInfo.GetNextTextElement(people.Trim()).ToUpperInvariant(),
                        Due = due, Color = color, Tint = tintBrush },
                    ToolTip = $"{item.ProjectTitle} · {item.Agency}\n{item.Task}\n{item.DueLabel}\n{people}".Trim()
                };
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
