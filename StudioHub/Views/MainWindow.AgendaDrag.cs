using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static StudioHub.WorkspaceDialogs;

namespace StudioHub;

public partial class MainWindow
{
    private StackPanel? destination;
    private Brush? previousBackground;

    private void EnableMove(Button card, MyDayItem item, StackPanel source)
    {
        if (!DemoStore.CanMoveCard(account, item)) return;
        if (item.Activity == "Deadline" && store.Projects.Any(p => p.Id == item.ProjectId &&
            p.DeliveredOn != null && (!p.CompletedByAdmin || p.ActiveBatch != null))) return;
        card.ToolTip += item.Activity == "Deadline" ? "\nDrag to change project status." : "\nDrag to change board status.";
        var menu = new ContextMenu();
        if (DemoStore.CanReschedule(account, item) && !(item.Activity == "Deadline" && source.Tag is DemoStore.CompletedLane))
        {
            var edit = new MenuItem { Header = "Reschedule…" };
            edit.Click += (_, _) => ChangeDate(item);
            menu.Items.Add(edit);
            menu.Items.Add(new Separator());
        }
        foreach (string status in new[] { DemoStore.ProjectsLane, DemoStore.VariationsLane, DemoStore.HoldLane, DemoStore.CompletedLane })
        {
            if (item.Activity == "Deadline" && status == DemoStore.CompletedLane &&
                (account.Role != DemoRole.Admin || !account.Can(P.ReviewFinal))) continue;
            if (item.Activity == "Deadline" && status == DemoStore.HoldLane && !account.Can(P.Holds)) continue;
            var move = new MenuItem { Header = status, IsChecked = Equals(source.Tag, status), IsEnabled = !Equals(source.Tag, status) };
            move.Click += (_, _) => MoveBoardCard(item, status);
            menu.Items.Add(move);
        }
        card.ContextMenu = menu;
        Point start = default;
        bool pressed = false, dragging = false;
        var offset = new TranslateTransform();
        card.RenderTransform = offset;

        bool Moved(Point point) => (point - start).LengthSquared >= 16;
        void Reset()
        {
            pressed = dragging = false;
            offset.X = offset.Y = 0;
            card.Opacity = 1;
            card.ClearValue(CursorProperty);
            Panel.SetZIndex(card, 0);
            Panel.SetZIndex(source, 0);
            Highlight(null);
            if (card.IsMouseCaptured) card.ReleaseMouseCapture();
        }

        card.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (pressed) return;
            card.Focus();
            start = e.GetPosition(AgendaBoard);
            pressed = card.CaptureMouse();
            e.Handled = pressed;
        };
        card.PreviewMouseMove += (_, e) =>
        {
            if (!pressed) return;
            if (e.LeftButton != MouseButtonState.Pressed) { Reset(); return; }
            var point = e.GetPosition(AgendaBoard);
            if (!dragging && !Moved(point)) return;
            e.Handled = true;
            if (!dragging)
            {
                dragging = true;
                Panel.SetZIndex(source, 1);
                Panel.SetZIndex(card, 1);
                card.Opacity = .8;
            }
            offset.X = point.X - start.X;
            offset.Y = point.Y - start.Y;
            var lane = DropLane(point);
            Highlight(lane);
            card.Cursor = lane == null ? Cursors.No : Cursors.SizeAll;
        };
        card.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            e.Handled = true;
            var point = e.GetPosition(AgendaBoard);
            bool moved = dragging || Moved(point);
            var destinationTag = DropLane(point)?.Tag;
            Reset();
            if (!moved) OpenAgendaItem(item);
            else if (destinationTag is string lane && !Equals(source.Tag, lane)) MoveBoardCard(item, lane);
        };
        card.LostMouseCapture += (_, _) => { if (pressed) Reset(); };
        card.PreviewKeyDown += (_, e) =>
        {
            if (pressed && e.Key == Key.Escape) { Reset(); e.Handled = true; }
        };
    }

    // Use the grid cells, including gutters and empty space, regardless of the child under the pointer.
    private StackPanel? DropLane(Point point)
    {
        int count = AgendaBoard.Children.Count;
        int columns = AgendaBoard.Columns;
        if (count == 0 || columns == 0 || point.X < 0 || point.Y < 0 ||
            point.X >= AgendaBoard.ActualWidth || point.Y >= AgendaBoard.ActualHeight) return null;
        int rows = (count + columns - 1) / columns;
        int x = (int)(point.X * columns / AgendaBoard.ActualWidth);
        int y = (int)(point.Y * rows / AgendaBoard.ActualHeight);
        int index = y * columns + x;
        return index < count && AgendaBoard.Children[index] is StackPanel { Tag: not null } lane ? lane : null;
    }

    private void Highlight(StackPanel? lane)
    {
        if (destination == lane) return;
        if (destination != null) destination.Background = previousBackground;
        destination = lane;
        if (lane == null) return;
        previousBackground = lane.Background;
        lane.Background = new SolidColorBrush(Color.FromArgb(42,0,120,104));
    }

    private void ChangeDate(MyDayItem item)
    {
        var today = DemoStore.CairoToday();
        var proposed = !item.Undated && item.Due >= today ? item.Due : today;
        var timed = item.Activity is "Meeting" or "Checkpoint";
        var dialog = DialogWindow(this, "Reschedule", 470, timed ? 475 : 395);
        var panel = new StackPanel { Margin = new Thickness(24) };
        dialog.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(new TextBlock { Text = item.ProjectTitle, Style = (Style)FindResource("SectionTitle"), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(Caption(item.Task + " · " + item.PersonName));
        panel.Children.Add(Caption("Currently " + item.DueLabel));
        var day = FormDate(panel, "New date", proposed);
        day.DisplayDateStart = today.ToDateTime(TimeOnly.MinValue);
        ComboBox? clock = null;
        if (timed)
        {
            clock = FormSelect(panel, item.Activity == "Meeting" ? "Cairo time" : "Cairo time (optional)", ClockOptions());
            clock.IsEditable = true;
            clock.SelectedIndex = -1;
            clock.Text = item.Time?.ToString("h:mm tt", CultureInfo.InvariantCulture) ?? "";
        }
        var message = Caption("Choose a date and save to update the schedule.");
        message.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(message);
        var actions = new WrapPanel { Margin = new Thickness(0,12,0,0) };
        panel.Children.Add(actions);
        var save = WorkspaceButton("Save date");
        save.Style = (Style)FindResource("Primary");
        actions.Children.Add(save);
        var useToday = WorkspaceButton("Today");
        useToday.Click += (_, _) => day.Date = today;
        actions.Children.Add(useToday);
        var cancel = WorkspaceButton("Cancel");
        cancel.IsCancel = true;
        actions.Children.Add(cancel);
        save.Click += (_, _) =>
        {
            try
            {
                var date = RequiredDate(day);
                var time = clock == null ? null : ParseClock(clock.Text);
                if (date == item.Due && time == item.Time) { message.Text = "Choose a different date or time."; return; }
                store.Reschedule(account, item, date, time);
                dialog.DialogResult = true;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            { message.Text = ex.Message; }
        };
        if (dialog.ShowDialog() != true) return;
        LoadMyDay();
        StatusText.Text = $"{item.ProjectTitle} · {item.Task} rescheduled to {Project.FormatDate(RequiredDate(day))}.";
    }
}
