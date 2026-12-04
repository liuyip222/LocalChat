using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace LocalChat;

public partial class MainWindow
{
    private const double SidebarDockThreshold = 600;
    private double preferredSidebarWidth = 210;
    private long selectedConversationId = 1;
    private bool refreshingConversations;
    private bool organizationClosing;
    private readonly Dictionary<long, ConversationDraft> drafts = [];
    private readonly DispatcherTimer reminderTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly Dictionary<long, Window> openReminders = [];
    private sealed record ConversationDraft(string Text, List<PendingFile> Files, string Keyword, DateTime? From, DateTime? To, int Kind, bool SearchOpen);

    private SearchFilter Scope(SearchFilter filter) => filter with { ConversationId = selectedConversationId == 1 ? null : selectedConversationId };

    private void InitializeOrganization()
    {
        preferredSidebarWidth = double.IsFinite(settings.SidebarWidth) ? Math.Clamp(settings.SidebarWidth, 140, 360) : 210;
        RefreshConversations();
        UpdateSidebarLayout();
        reminderTimer.Tick += (_, _) => CheckReminders();
        Loaded += (_, _) => { reminderTimer.Start(); CheckReminders(); };
        Closed += (_, _) =>
        {
            reminderTimer.Stop();
            foreach (var reminder in openReminders.Values.ToArray()) reminder.Close();
        };
    }

    private void RefreshConversations()
    {
        refreshingConversations = true;
        try
        {
            ConversationsList.ItemsSource = store.GetConversations();
            ConversationsList.SelectedItem = ConversationsList.Items.Cast<Conversation>().First(c => c.Id == selectedConversationId);
            Title = "LocalChat · " + ((Conversation)ConversationsList.SelectedItem).Name;
        }
        finally { refreshingConversations = false; }
    }

    private void OnToggleSidebar(object sender, RoutedEventArgs e)
    {
        var visible = Sidebar.Visibility == Visibility.Visible;
        Sidebar.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        UpdateSidebarLayout();
        UpdateSearchLayout();
        UpdateCompactComposer();
    }

    private void UpdateSidebarLayout()
    {
        if (Sidebar == null) return;
        // On compact windows the drawer overlays the chat instead of crushing the composer.
        SidebarColumn.Width = new GridLength(Sidebar.Visibility == Visibility.Visible && ActualWidth >= SidebarDockThreshold ? SidebarWidthForWindow() : 0);
        Sidebar.Width = SidebarWidthForWindow();
        // A zero-width dock column can clip its children; let the overlay span the chat column.
        Grid.SetColumnSpan(Sidebar, ActualWidth < SidebarDockThreshold ? 2 : 1);
        Sidebar.HorizontalAlignment = HorizontalAlignment.Left;
        Panel.SetZIndex(Sidebar, 4);
        if (SidebarToggle != null) SidebarToggle.Margin = new Thickness(Sidebar.Visibility == Visibility.Visible ? Sidebar.Width + 8 : 8, 6, 0, 0);
    }

    private double SidebarWidthForWindow() => ActualWidth >= SidebarDockThreshold
        ? Math.Clamp(preferredSidebarWidth, 140, Math.Max(140, Math.Min(360, ActualWidth - 360)))
        : Math.Clamp(preferredSidebarWidth, 140, Math.Max(140, Math.Min(360, (ActualWidth > 0 ? ActualWidth : Width) - 64)));

    private void OnSidebarResize(object sender, DragDeltaEventArgs e)
    {
        preferredSidebarWidth = Math.Clamp(Sidebar.Width + e.HorizontalChange, 140, 360);
        UpdateSidebarLayout();
        UpdateSearchLayout();
    }

    private void OnSidebarResizeCompleted(object sender, DragCompletedEventArgs e)
    {
        settings.SidebarWidth = preferredSidebarWidth;
        try { settings.Save(); }
        catch (Exception ex) { Status.Text = "侧栏宽度保存失败：" + ex.Message; }
    }

    private void RememberDraft() => drafts[selectedConversationId] = new(Composer.Text, pending.ToList(), SearchText.Text, FromDate.SelectedDate, ToDate.SelectedDate, KindFilter.SelectedIndex, searchOpen);

    private async void OnConversationSelection(object sender, SelectionChangedEventArgs e)
    {
        if (refreshingConversations || ConversationsList.SelectedItem is not Conversation c || c.Id == selectedConversationId) return;
        if (busy) { RefreshConversations(); return; }
        await RunAsync(async () =>
        {
            RememberDraft();
            selectedConversationId = c.Id;
            Title = "LocalChat · " + c.Name;
            drafts.Remove(c.Id, out var draft);
            Composer.Text = draft?.Text ?? "";
            pending.Clear();
            foreach (var file in draft?.Files ?? []) pending.Add(file);
            UpdatePending();
            SearchText.Text = draft?.Keyword ?? "";
            FromDate.SelectedDate = draft?.From;
            ToDate.SelectedDate = draft?.To;
            KindFilter.SelectedIndex = draft?.Kind ?? 0;
            searchOpen = draft?.SearchOpen ?? false;
            activeFilter = Scope(new());
            InvalidateSearch();
            SearchCount.Text = "搜索范围：" + (c.IsMain ? "所有会话" : c.Name);
            UpdateSidebarLayout();
            UpdateSearchLayout();
            await LoadLatestAsync();
            Composer.Focus();
        });
    }

    private string? AskConversationName(string title, string initial = "")
    {
        var input = new TextBox { Text = initial, MaxLength = 60, Margin = new Thickness(16) };
        var save = new Button { Content = "保存", IsDefault = true, Margin = new Thickness(16), HorizontalAlignment = HorizontalAlignment.Right };
        var panel = new DockPanel();
        DockPanel.SetDock(save, Dock.Bottom); panel.Children.Add(save); panel.Children.Add(input);
        var dialog = new Window { Owner = this, Title = title, Width = 360, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel, Background = Background };
        save.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(input.Text)) dialog.DialogResult = true; };
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog() == true ? input.Text : null;
    }

    private void OnNewConversation(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (AskConversationName("新建主题会话") is not { } name) return;
        try
        {
            var id = store.SaveConversation(name);
            RefreshConversations();
            ConversationsList.SelectedItem = ConversationsList.Items.Cast<Conversation>().First(c => c.Id == id);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "新建会话失败"); }
    }

    private void OnRenameConversation(object sender, RoutedEventArgs e)
    {
        if (busy || ((FrameworkElement)sender).DataContext is not Conversation c) return;
        if (c.IsMain) { Status.Text = "主会话名称固定，不能修改。"; return; }
        if (AskConversationName("重命名会话", c.Name) is not { } name) return;
        try { store.SaveConversation(name, c.Id); RefreshConversations(); InvalidateSearch(); _ = RunAsync(LoadLatestAsync); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "重命名失败"); }
    }

    private async void OnDeleteConversation(object sender, RoutedEventArgs e)
    {
        if (busy || ((FrameworkElement)sender).DataContext is not Conversation c) return;
        if (c.IsMain) { Status.Text = "主会话不能删除。"; return; }
        if (MessageBox.Show(this, $"删除“{c.Name}”？消息和附件会保留在主会话，未发送草稿将丢弃。", "删除主题会话", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunAsync(async () =>
        {
            store.DeleteConversation(c.Id);
            if (c.Id == selectedConversationId)
            {
                foreach (var f in pending) DeleteTemp(f);
                Composer.Clear(); pending.Clear(); UpdatePending();
                selectedConversationId = 1;
                drafts.Remove(1, out var mainDraft);
                Composer.Text = mainDraft?.Text ?? "";
                foreach (var f in mainDraft?.Files ?? []) pending.Add(f);
                SearchText.Text = mainDraft?.Keyword ?? "";
                FromDate.SelectedDate = mainDraft?.From;
                ToDate.SelectedDate = mainDraft?.To;
                KindFilter.SelectedIndex = mainDraft?.Kind ?? 0;
                searchOpen = mainDraft?.SearchOpen ?? false;
                activeFilter = Scope(new());
                UpdatePending(); UpdateSearchLayout();
            }
            if (drafts.Remove(c.Id, out var draft)) foreach (var f in draft.Files) DeleteTemp(f);
            RefreshConversations(); InvalidateSearch(); await LoadLatestAsync();
        });
    }

    private void CleanupDrafts()
    {
        organizationClosing = true;
        reminderTimer.Stop();
        foreach (var file in pending.Concat(drafts.Values.SelectMany(d => d.Files))) DeleteTemp(file);
    }

    private void OnPlans(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        new PlansWindow(store) { Owner = this }.ShowDialog();
        CheckReminders();
    }

    private void CheckReminders()
    {
        if (busy || !IsVisible) return;
        try
        {
            foreach (var plan in store.GetPlans())
            {
                if (openReminders.ContainsKey(plan.Id) || plan.DueAt(DateTime.Now) is not { } due) continue;
                // No Owner: owned windows are hidden when their owner is minimized.
                var reminder = new Window { Title = "LocalChat · 计划提醒", Width = 420, SizeToContent = SizeToContent.Height, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Background, Foreground = Foreground, FontFamily = FontFamily };
                openReminders.Add(plan.Id, reminder);
                var panel = new StackPanel { Margin = new Thickness(22) };
                panel.Children.Add(new TextBlock { Text = plan.Title, FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                panel.Children.Add(new TextBlock { Text = $"计划时间：{due:yyyy-MM-dd HH:mm}\n{plan.Notes}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 14), MaxHeight = 240 });
                var acknowledge = new Button { Content = "知道了", IsDefault = true };
                panel.Children.Add(acknowledge); reminder.Content = panel;
                acknowledge.Click += (_, _) => reminder.Close();
                reminder.Closed += (_, _) =>
                {
                    openReminders.Remove(plan.Id);
                    if (organizationClosing) return;
                    // Reload to preserve edits or completion made while this reminder was visible.
                    try
                    {
                        var current = store.GetPlans().FirstOrDefault(p => p.Id == plan.Id);
                        if (current != null && current.Mode == plan.Mode && current.StartDate == plan.StartDate && (current.Mode != "daily" || current.EndDate == plan.EndDate) && current.Time == plan.Time)
                        { current.LastReminder = due; store.SavePlan(current); }
                    }
                    catch (Exception ex) { Status.Text = "提醒状态保存失败：" + ex.Message; }
                };
                reminder.Show();
                System.Media.SystemSounds.Asterisk.Play();
            }
        }
        catch (Exception ex) { Status.Text = "读取计划失败：" + ex.Message; }
    }
}
