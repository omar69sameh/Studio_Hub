using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace StudioHub;

public sealed class CalendarDatePicker : DatePicker
{
    private DatePickerTextBox? dateText;

    internal DateOnly? Date
    {
        get => SelectedDate is DateTime selected ? DateOnly.FromDateTime(selected) : null;
        set
        {
            SelectedDate = value?.ToDateTime(TimeOnly.MinValue);
            DisplayDate = SelectedDate ?? DemoStore.CairoToday().ToDateTime(TimeOnly.MinValue);
        }
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        dateText = GetTemplateChild("PART_TextBox") as DatePickerTextBox;
        if (dateText is not null)
            dateText.IsReadOnly = true;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (dateText?.IsMouseOver == true)
        {
            IsDropDownOpen = true;
            e.Handled = true;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!IsDropDownOpen && dateText?.IsKeyboardFocusWithin == true && e.Key is Key.Enter or Key.Space)
        {
            IsDropDownOpen = true;
            e.Handled = true;
        }
    }
}
