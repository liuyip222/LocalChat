using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace LocalChat;

public sealed class PlanEditorWindow : Window
{
    public Plan? SavedPlan { get; private set; }
    public PlanEditorWindow(ChatStore store, Plan? existing = null)
    {
        var next = DateTime.Now.AddMinutes(5);
        var p = existing ?? new Plan { StartDate = next.Date, EndDate = next.Date, Time = new(next.Hour, next.Minute, 0) };
        var title = new TextBox { Text = p.Title, MaxLength = 200 };
        var notes = new TextBox { Text = p.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var mode = new ComboBox { SelectedIndex = p.Mode == "daily" ? 2 : p.Mode == "once" ? 1 : 0, ItemsSource = new[] { "仅记录，不提醒", "指定时间单次提醒", "日期范围内每天提醒" }, Padding = new Thickness(8) };
        var start = new DatePicker { SelectedDate = p.StartDate, DisplayDate = p.StartDate, SelectedDateFormat = DatePickerFormat.Short };
        var end = new DatePicker { SelectedDate = p.EndDate, DisplayDate = p.EndDate, SelectedDateFormat = DatePickerFormat.Short };
        var time = new TextBox { Text = p.Time.ToString(@"hh\:mm") };
        var completed = new CheckBox { Content = "已完成（不再提醒）", IsChecked = p.Completed, Margin = new Thickness(0, 16, 0, 12) };
        var panel = new StackPanel { Margin = new Thickness(20) };
        TextBlock Field(string label, UIElement control)
        {
            var text = new TextBlock { Text = label, Margin = new Thickness(0, 10, 0, 6) };
            panel.Children.Add(text); panel.Children.Add(control); return text;
        }
        Field("计划名称 *", title); Field("详细内容", notes); Field("提醒方式", mode);
        var startLabel = Field("提醒日期", start);
        var endLabel = Field("结束日期（包含此日）", end);
        var timeLabel = Field("提醒时间（24 小时制 HH:mm）", time);
        panel.Children.Add(completed);
        var save = new Button { Content = "保存计划", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(save);
        Title = existing == null ? "新建计划" : "编辑计划";
        Width = 460; Height = 680; MaxHeight = SystemParameters.WorkArea.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(244, 246, 243));
        Foreground = new SolidColorBrush(Color.FromRgb(38, 61, 50));
        FontFamily = new FontFamily("Microsoft YaHei UI"); FontSize = 14;
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var dialog = this;
        NameScope.SetNameScope(this, new NameScope());
        RegisterName("PlanTitle", title); RegisterName("PlanNotes", notes); RegisterName("ReminderMode", mode);
        RegisterName("ReminderDate", start); RegisterName("ReminderEndDate", end); RegisterName("ReminderTime", time);
        RegisterName("ReminderDateLabel", startLabel); RegisterName("ReminderEndDateLabel", endLabel);
        RegisterName("SavePlanButton", save);

        void UpdateMode()
        {
            var reminders = mode.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
            startLabel.Text = mode.SelectedIndex == 2 ? "开始日期" : "提醒日期（可选择未来任意日期）";
            start.Visibility = startLabel.Visibility = time.Visibility = timeLabel.Visibility = reminders;
            end.Visibility = endLabel.Visibility = mode.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        }
        mode.SelectionChanged += (_, _) => UpdateMode(); UpdateMode();
        save.Click += (_, _) =>
        {
            try
            {
                var reminderMode = new[] { "none", "once", "daily" }[mode.SelectedIndex];
                // Read the editable text explicitly: clicking Save / pressing Enter must not reuse an uncommitted old SelectedDate.
                var startDate = reminderMode == "none" ? p.StartDate : ReadDate(start);
                var endDate = reminderMode == "daily" ? ReadDate(end) : startDate;
                var parsed = p.Time;
                if (reminderMode != "none" && !TimeSpan.TryParseExact(time.Text.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out parsed)) throw new ArgumentException("提醒时间请使用 HH:mm 格式，例如 09:30。");
                var updated = new Plan { Id = p.Id, Title = title.Text, Notes = notes.Text, Mode = reminderMode, StartDate = startDate, EndDate = endDate, Time = parsed, Completed = completed.IsChecked == true };
                var current = store.GetPlans().FirstOrDefault(x => x.Id == p.Id);
                if (current != null && current.Mode == updated.Mode && current.StartDate == updated.StartDate && (current.Mode != "daily" || current.EndDate == updated.EndDate) && current.Time == updated.Time)
                    updated.LastReminder = current.LastReminder;
                store.SavePlan(updated);
                SavedPlan = updated;
                Close();
            }
            catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "请检查计划内容"); }
        };

    }

    private static DateTime ReadDate(DatePicker picker)
    {
        var text = ((picker.Template?.FindName("PART_TextBox", picker) as DatePickerTextBox)?.Text ?? picker.Text)?.Trim();
        if (!string.IsNullOrEmpty(text) && (DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var date)
            || DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out date))) return date.Date;
        throw new ArgumentException("请选择有效的提醒日期，例如 2027-01-15。");
    }
}
