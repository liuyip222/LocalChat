using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace LocalChat;

public sealed class PlansWindow : Window
{
    private readonly ChatStore store;
    private readonly ListBox list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private static readonly Style CompletionStyle = (Style)XamlReader.Parse("""
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="CheckBox">
          <Setter Property="Cursor" Value="Hand"/>
          <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="CheckBox">
            <Grid Width="18" Height="18" Background="Transparent">
              <Ellipse x:Name="Circle" Margin="1" Stroke="#82958A" StrokeThickness="1.2"/>
              <Path x:Name="Tick" Data="M4,8 L7,11 L13,5" Stroke="#39745C" StrokeThickness="1.4" StrokeStartLineCap="Round" StrokeEndLineCap="Round" Visibility="Collapsed"/>
            </Grid>
            <ControlTemplate.Triggers>
              <Trigger Property="IsChecked" Value="True"><Setter TargetName="Tick" Property="Visibility" Value="Visible"/><Setter TargetName="Circle" Property="Stroke" Value="#39745C"/></Trigger>
              <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Circle" Property="Stroke" Value="#39745C"/></Trigger>
              <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Circle" Property="Fill" Value="#D4E4D0"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate></Setter.Value></Setter>
        </Style>
        """);
    private static readonly Style PlanRowStyle = (Style)XamlReader.Parse("""
        <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ListBoxItem">
          <Setter Property="HorizontalContentAlignment" Value="Stretch"/><Setter Property="Padding" Value="0"/>
          <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ListBoxItem">
            <Border x:Name="Row" Background="Transparent" CornerRadius="6"><ContentPresenter/></Border>
            <ControlTemplate.Triggers>
              <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Row" Property="Background" Value="#ECF2E9"/></Trigger>
              <Trigger Property="IsSelected" Value="True"><Setter TargetName="Row" Property="Background" Value="#E5EEE2"/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate></Setter.Value></Setter>
        </Style>
        """);

    public PlansWindow(ChatStore store)
    {
        this.store = store;
        Title = "计划与提醒"; Width = 720; Height = 580; MinWidth = 460; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(244, 246, 243));
        Foreground = new SolidColorBrush(Color.FromRgb(38, 61, 50));
        FontFamily = new FontFamily("Microsoft YaHei UI"); FontSize = 14;
        var panel = new DockPanel { Margin = new Thickness(20) };
        var header = new StackPanel();
        var actions = new WrapPanel();
        AddButton(actions, "＋ 新建计划", () => Edit(null));
        AddButton(actions, "编辑", () => { if (Selected is { } p) Edit(p); });
        AddButton(actions, "删除", () =>
        {
            if (Selected is { } p && MessageBox.Show(this, $"删除计划“{p.Title}”？", "删除计划", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            { store.DeletePlan(p.Id); Reload(); }
        });
        header.Children.Add(actions);
        DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header);
        list.ItemContainerStyle = PlanRowStyle;
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        var frame = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(220, 229, 223)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(6), Margin = new Thickness(0, 10, 0, 0), Child = list };
        panel.Children.Add(frame); Content = panel;
        list.MouseDoubleClick += (_, e) =>
        {
            for (var node = e.OriginalSource as DependencyObject; node != null && node != list; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
                if (node is CheckBox) return;
            if (Selected is { } p) Edit(p);
        };
        Reload();
    }

    private Plan? Selected => (list.SelectedItem as ListBoxItem)?.Tag as Plan;
    private void AddButton(Panel panel, string label, Action action)
    {
        var button = new Button { Content = label, FontSize = 12, Padding = new Thickness(10, 6, 10, 6) };
        button.Click += (_, _) => { try { action(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "操作失败"); } };
        panel.Children.Add(button);
    }

    private void Reload()
    {
        var selectedId = Selected?.Id;
        list.Items.Clear();
        foreach (var p in store.GetPlans().OrderBy(p => p.Completed).ThenBy(p => p.Mode == "none" ? DateTime.MaxValue : p.StartDate + p.Time))
        {
            var content = new Grid { Margin = new Thickness(8, 7, 8, 7), MinHeight = 20 };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var completed = new CheckBox { IsChecked = p.Completed, Style = CompletionStyle, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), ToolTip = p.Completed ? "恢复计划" : "完成计划" };
            AutomationProperties.SetName(completed, (p.Completed ? "恢复计划：" : "完成计划：") + p.Title);
            var title = new TextBlock { Text = p.Title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Foreground = p.Completed ? new SolidColorBrush(Color.FromRgb(142, 155, 145)) : Foreground, ToolTip = p.Title };
            var time = new TextBlock { Text = p.Mode == "none" ? "—" : p.Mode == "daily" ? $"每天 {p.Time:hh\\:mm}" : $"{p.StartDate:yyyy-MM-dd} {p.Time:hh\\:mm}", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(125, 142, 129)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), ToolTip = p.Summary };
            Grid.SetColumn(title, 1); Grid.SetColumn(time, 2);
            content.Children.Add(completed); content.Children.Add(title); content.Children.Add(time);
            var item = new ListBoxItem { Content = content, Tag = p };
            list.Items.Add(item);
            if (p.Id == selectedId) list.SelectedItem = item;
            completed.Click += (_, e) =>
            {
                e.Handled = true;
                try
                {
                    var current = store.GetPlans().FirstOrDefault(plan => plan.Id == p.Id);
                    if (current != null) { current.Completed = completed.IsChecked == true; store.SavePlan(current); }
                    list.SelectedItem = item;
                    Reload();
                }
                catch (Exception ex) { completed.IsChecked = p.Completed; MessageBox.Show(this, ex.Message, "计划状态保存失败"); }
            };
        }
        if (list.Items.Count == 0) list.Items.Add(new ListBoxItem { Content = "暂无计划，点击“＋ 新建计划”开始。", IsEnabled = false });
    }

    private void Edit(Plan? existing)
    {
        var dialog = new PlanEditorWindow(store, existing) { Owner = this };
        dialog.ShowDialog();
        if (dialog.SavedPlan != null) Reload();
    }
}
