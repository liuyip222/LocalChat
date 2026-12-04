using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LocalChat;

internal static class OrganizationUiTests
{
    internal static void Run(string root, Action<bool, string> check)
    {
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        if (Application.Current == null)
        {
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();
        }
        var store = new ChatStore(Path.Combine(root, "ui-organization"));
        var topic = store.SaveConversation("工作笔记");
        store.SendAsync("主会话的记录", []).GetAwaiter().GetResult();
        store.SendAsync("主题里的项目记录", [], conversationId: topic).GetAwaiter().GetResult();
        var window = new MainWindow(new Settings(), store);
        var conversations = (ListBox)window.FindName("ConversationsList");
        var messages = (ListBox)window.FindName("MessagesList");
        var composer = (TextBox)window.FindName("Composer");
        var search = (TextBox)window.FindName("SearchText");
        var results = (ListBox)window.FindName("SearchResults");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        void Wait(Func<bool> waiting)
        {
            var elapsed = Stopwatch.StartNew();
            while (waiting())
            {
                if (elapsed.Elapsed > TimeSpan.FromSeconds(10)) throw new Exception("UI operation timed out");
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(1);
            }
        }
        void Idle() => Wait(() => (bool)typeof(MainWindow).GetField("busy", flags)!.GetValue(window)!);
        void Search()
        {
            var task = (Task)typeof(MainWindow).GetMethod("SearchAsync", flags)!.Invoke(window, [false])!;
            Wait(() => !task.IsCompleted); task.GetAwaiter().GetResult();
        }
        composer.Text = "主会话草稿"; search.Text = "主会话";
        conversations.SelectedItem = conversations.Items.Cast<Conversation>().Single(c => c.Id == topic); Idle();
        check(composer.Text == "" && search.Text == "" && messages.Items.Cast<Message>().Single().ConversationId == topic, "switching to a topic isolates timeline, composer and search");
        composer.Text = "主题草稿"; search.Text = "主会话"; Search();
        check(results.Items.Count == 0, "topic UI search excludes main-only records");
        conversations.SelectedItem = conversations.Items.Cast<Conversation>().Single(c => c.Id == 1); Idle();
        check(composer.Text == "主会话草稿" && search.Text == "主会话" && messages.Items.Count == 2, "switching back restores main draft and aggregates topic messages");
        Search(); check(results.Items.Count == 1, "main UI search includes its own records");
        search.Text = "项目"; Search(); check(results.Items.Count == 1, "main UI search includes topic records");
        conversations.SelectedItem = conversations.Items.Cast<Conversation>().Single(c => c.Id == topic); Idle();
        check(composer.Text == "主题草稿" && search.Text == "主会话", "each topic retains its own unsent draft and search text");
        composer.Clear();
        conversations.SelectedItem = conversations.Items.Cast<Conversation>().Single(c => c.Id == 1); Idle();
        composer.Clear();
        var toggle = (Button)window.FindName("SidebarToggle");
        ((Border)window.FindName("Sidebar")).Visibility = Visibility.Visible;
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(((Border)window.FindName("Sidebar")).Visibility == Visibility.Collapsed, "sidebar toggle collapses the drawer");
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(((Border)window.FindName("Sidebar")).Visibility == Visibility.Visible, "sidebar toggle restores the drawer");

        // Render synthetic fixtures without capturing the user's desktop or accessing their database.
        var artifacts = Path.Combine(Directory.GetCurrentDirectory(), "artifacts");
        Directory.CreateDirectory(artifacts);
        void Render(Window target, string name, int width, int height)
        {
            target.Width = width; target.Height = height;
            target.WindowStartupLocation = WindowStartupLocation.Manual;
            target.Left = -20000; target.Top = -20000; target.ShowActivated = false; target.ShowInTaskbar = false;
            if (!target.IsVisible) target.Show();
            Idle(); target.UpdateLayout();
            var content = (FrameworkElement)target.Content;
            var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            var background = new DrawingVisual();
            using (var drawing = background.RenderOpen()) drawing.DrawRectangle(target.Background, null, new Rect(0, 0, width, height));
            image.Render(background);
            image.Render(content);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(Path.Combine(artifacts, name)); encoder.Save(stream);
        }
        Render(window, "conversations-preview.png", 1080, 800);
        var sidebar = (Border)window.FindName("Sidebar");
        var newConversation = (Button)window.FindName("NewConversationButton");
        check(newConversation.TransformToAncestor(sidebar).Transform(new Point()).Y >= conversations.TransformToAncestor(sidebar).Transform(new Point(0, conversations.ActualHeight)).Y,
            "new conversation row sits directly below the conversation list");
        check(window.FindName("ConversationTitle") == null && ((Grid)toggle.Parent).Background == null,
            "chat header removes the title, plans shortcut and background strip");
        check(((Grid)toggle.Parent).RowDefinitions.Count == 0 && toggle.VerticalAlignment == VerticalAlignment.Top && Panel.GetZIndex(toggle) > Panel.GetZIndex(sidebar),
            "sidebar toggle floats above the content without reserving a header row");
        check(sidebar.TransformToAncestor((Grid)toggle.Parent).Transform(new Point()).Y == 0 && toggle.Margin.Left >= sidebar.Width,
            "sidebar and chat start at the top while the floating toggle follows the sidebar edge");
        var thumb = (Thumb)window.FindName("SidebarResizeThumb");
        void Drag(double delta) => thumb.RaiseEvent(new DragDeltaEventArgs(delta, 0) { RoutedEvent = Thumb.DragDeltaEvent });
        Drag(50);
        check(sidebar.Width == 260 && ((ColumnDefinition)window.FindName("SidebarColumn")).Width.Value == 260,
            "dragging the sidebar edge resizes both sidebar and chat column");
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(sidebar.Width == 260, "sidebar width survives collapse and expansion");
        Render(window, "conversations-medium-preview.png", 640, 640);
        check(((ColumnDefinition)window.FindName("SidebarColumn")).Width.Value > 0,
            "640 DIP window keeps the sidebar docked below the old 750 DIP threshold");
        conversations.SelectedItem = conversations.Items.Cast<Conversation>().Single(c => c.Id == topic); Idle();
        check(sidebar.Visibility == Visibility.Visible, "switching topics at medium width no longer automatically hides the sidebar");
        Render(window, "conversations-resizable-preview.png", 1080, 800);
        Drag(-5000); check(sidebar.Width == 140, "sidebar drag clamps its minimum width");
        Drag(5000); check(sidebar.Width == 360, "sidebar drag clamps its maximum width");
        Drag(-100);
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Render(window, "conversations-compact-preview.png", 480, 640);
        check(((ColumnDefinition)window.FindName("SidebarColumn")).Width.Value == 0 && composer.ActualWidth > 350,
            "compact layout keeps the composer usable when the drawer is collapsed");
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(((ColumnDefinition)window.FindName("SidebarColumn")).Width.Value == 0 && ((Border)window.FindName("Sidebar")).Visibility == Visibility.Visible,
            "compact drawer opens as an overlay without squeezing the composer");
        Render(window, "conversations-280-preview.png", 280, 640);
        check(window.ActualWidth == 280 && sidebar.Visibility == Visibility.Visible && sidebar.Width <= 216 && Grid.GetColumnSpan(sidebar) == 2,
            "280 DIP window allows a fully visible sidebar overlay");
        var rootGrid = (Grid)toggle.Parent;
        check(toggle.TransformToAncestor(rootGrid).Transform(new Point(toggle.ActualWidth, 0)).X <= rootGrid.ActualWidth,
            "floating collapse button remains reachable at 280 DIPs");
        conversations.SelectedItem = conversations.Items.Cast<Conversation>().Single(c => c.Id == 1); Idle();
        check(sidebar.Visibility == Visibility.Visible, "switching conversations at 280 DIPs does not auto-collapse the sidebar");
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Render(window, "conversations-280-collapsed-preview.png", 280, 640);
        var sendButton = (Button)window.FindName("SendButton");
        var composerBorder = (Border)window.FindName("ComposerBorder");
        check(sendButton.TransformToAncestor(composerBorder).Transform(new Point(sendButton.ActualWidth, 0)).X <= composerBorder.ActualWidth,
            "send button stays within the compact composer at 280 DIPs");
        var notePlan = new Plan { Title = "阅读与整理学习笔记", Notes = "记录今天的收获", Mode = "none" };
        store.SavePlan(notePlan);
        store.SavePlan(new Plan { Title = "准备源码发布分支并提交推送", Mode = "none", Completed = true });
        store.SavePlan(new Plan { Title = "整理项目资料", Mode = "once", StartDate = DateTime.Today.AddDays(2), Time = new(16, 30, 0) });
        store.SavePlan(new Plan { Title = "复盘当天学习内容", Mode = "daily", StartDate = DateTime.Today.AddDays(1), EndDate = DateTime.Today.AddDays(7), Time = new(21, 0, 0) });
        var plans = new PlansWindow(store);
        Render(plans, "plans-preview.png", 720, 580);
        var plansRoot = (DockPanel)plans.Content;
        check(!plansRoot.Children.OfType<TextBlock>().Any() && !((StackPanel)plansRoot.Children[0]).Children.OfType<TextBlock>().Any(),
            "plans page removes the introduction and bottom reminder explanation");
        var planList = (ListBox)plansRoot.Children.OfType<Border>().Single().Child;
        var noteRow = planList.Items.Cast<ListBoxItem>().Single(i => ((Plan)i.Tag).Id == notePlan.Id);
        var rowGrid = (Grid)noteRow.Content;
        var rowTexts = rowGrid.Children.OfType<TextBlock>().ToList();
        check(rowGrid.Children.OfType<CheckBox>().Count() == 1 && rowTexts.Count == 2 && rowTexts[0].Text == notePlan.Title && rowTexts.All(t => t.FontSize <= 13),
            "compact plan row contains a circular checkbox and only small title/time text");
        check(Grid.GetColumn(rowTexts[0]) == 1 && Grid.GetColumn(rowTexts[1]) == 2 && rowTexts[1].HorizontalAlignment == HorizontalAlignment.Right,
            "plan titles align left while times occupy the right-hand column");
        var completion = rowGrid.Children.OfType<CheckBox>().Single();
        completion.IsChecked = true; completion.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        check(store.GetPlans().Single(p => p.Id == notePlan.Id).Completed, "checking a compact plan row persists completion");
        var refreshedRow = (Grid)planList.Items.Cast<ListBoxItem>().Single(i => ((Plan)i.Tag).Id == notePlan.Id).Content;
        var restore = refreshedRow.Children.OfType<CheckBox>().Single();
        restore.IsChecked = false; restore.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        check(!store.GetPlans().Single(p => p.Id == notePlan.Id).Completed, "unchecking a compact plan row restores the plan");
        var editor = new PlanEditorWindow(store);
        Render(editor, "plan-editor-preview.png", 460, 680);
        ((TextBox)editor.FindName("PlanTitle")).Text = "未来日期单次提醒";
        ((ComboBox)editor.FindName("ReminderMode")).SelectedIndex = 1;
        var future = DateTime.Today.AddDays(35);
        var datePicker = (DatePicker)editor.FindName("ReminderDate");
        datePicker.ApplyTemplate();
        ((DatePickerTextBox)datePicker.Template.FindName("PART_TextBox", datePicker)).Text = future.ToString("yyyy-MM-dd");
        ((TextBox)editor.FindName("ReminderTime")).Text = "16:45";
        check(datePicker.Visibility == Visibility.Visible && ((DatePicker)editor.FindName("ReminderEndDate")).Visibility == Visibility.Collapsed,
            "one-time reminder exposes a future date field and hides the irrelevant end date");
        Render(editor, "plan-editor-future-preview.png", 460, 680);
        ((Button)editor.FindName("SavePlanButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var saved = store.GetPlans().Single(p => p.Title == "未来日期单次提醒");
        check(editor.SavedPlan != null && saved.Mode == "once" && saved.StartDate.Date == future && saved.Time == new TimeSpan(16, 45, 0),
            "saving a typed future date commits the date text instead of reusing today");
        check(saved.DueAt(future.AddHours(16)) == null && saved.DueAt(future.AddHours(17)) == future.AddHours(16).AddMinutes(45),
            "future one-time reminder fires only on its selected future date and time");
        saved.LastReminder = future.AddHours(16).AddMinutes(45);
        saved.EndDate = DateTime.Today; // A legacy single reminder may have an unrelated end date.
        store.SavePlan(saved);
        var editExisting = new PlanEditorWindow(store, saved);
        Render(editExisting, "plan-editor-existing-preview.png", 460, 680);
        check(((ComboBox)editExisting.FindName("ReminderMode")).SelectedIndex == 1 && ((DatePicker)editExisting.FindName("ReminderDate")).SelectedDate == future,
            "reopening a future reminder restores its mode and calendar date");
        ((Button)editExisting.FindName("SavePlanButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var unchanged = store.GetPlans().Single(p => p.Id == saved.Id);
        check(unchanged.LastReminder == saved.LastReminder, "editing an unchanged single reminder preserves acknowledgement despite a legacy end date");
        var dailyEditor = new PlanEditorWindow(store, unchanged);
        Render(dailyEditor, "plan-editor-daily-preview.png", 460, 680);
        ((ComboBox)dailyEditor.FindName("ReminderMode")).SelectedIndex = 2;
        var endPicker = (DatePicker)dailyEditor.FindName("ReminderEndDate");
        endPicker.SelectedDate = future.AddDays(2);
        check(endPicker.Visibility == Visibility.Visible, "daily mode exposes the inclusive end-date calendar");
        ((Button)dailyEditor.FindName("SavePlanButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var daily = store.GetPlans().Single(p => p.Id == saved.Id);
        check(daily.Mode == "daily" && daily.EndDate == future.AddDays(2) && daily.LastReminder == null,
            "daily reminder saves its future date range and resets acknowledgement when the schedule changes");
        plans.Close(); window.Close();
        check(true, "conversation and plans windows render with synthetic fixture data");
        SynchronizationContext.SetSynchronizationContext(previousContext);
    }
}
