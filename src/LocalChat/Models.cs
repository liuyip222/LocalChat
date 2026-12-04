using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;

namespace LocalChat;

public sealed class Settings
{
    public static string ConfigPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalChat", "settings.json");
    public string DataDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalChat", "Data");
    public string ExportDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "LocalChat");
    public bool EnterToSend { get; set; } = true;
    public bool HideWindowForScreenshot { get; set; }
    public double SidebarWidth { get; set; } = 210;
    public int DefaultWindowWidth { get; set; } = 1080;
    public int DefaultWindowHeight { get; set; } = 800;
    public List<string> PreviousDataDirectories { get; set; } = [];
    public static Settings Load() => File.Exists(ConfigPath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(ConfigPath)) ?? new() : new();
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
        var temp = ConfigPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, ConfigPath, true);
    }
}

public sealed class Attachment
{
    public string Id { get; set; } = "";
    public string RelativePath { get; set; } = "";
    public string OriginalName { get; set; } = "";
    public long Size { get; set; }
    public string Kind { get; set; } = "file";
    public string Hash { get; set; } = "";
    public string FullPath { get; set; } = "";
    public BitmapSource? Thumbnail { get; set; }
    public Visibility ImageVisibility => Thumbnail == null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility CopyImageVisibility => Kind == "image" ? Visibility.Visible : Visibility.Collapsed;
    public string Icon => Kind == "video" ? "▶" : Kind == "image" ? "▧" : "▤";
    public string Detail => $"{(Kind == "video" ? "视频" : Kind == "image" ? "图片" : "文件")} · {FormatSize(Size)}";
    public static string FormatSize(long value) => value >= 1073741824 ? $"{value / 1073741824d:0.##} GB" : value >= 1048576 ? $"{value / 1048576d:0.##} MB" : value >= 1024 ? $"{value / 1024d:0.#} KB" : $"{value} B";
}

public sealed class Message
{
    public long ConversationId { get; set; } = 1;
    public string ConversationName { get; set; } = "主会话";
    public string SourceLabel => "来自 · " + ConversationName;
    public long Id { get; set; }
    public string Text { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public List<Attachment> Attachments { get; set; } = [];
    public string Timestamp => CreatedUtc.ToLocalTime().ToString("yyyy年MM月dd日  HH:mm:ss");
    public Visibility TextVisibility => string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility TextActionsVisibility => string.IsNullOrWhiteSpace(Text) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility DateVisibility { get; set; } = Visibility.Visible;
    public string DateLabel => CreatedUtc.ToLocalTime().ToString("yyyy年MM月dd日 dddd");
}

public sealed record PendingFile(string Path, string Name, bool Temporary = false);

public sealed record SearchFilter(string Keyword = "", DateTime? From = null, DateTime? Until = null, string Kind = "all", long? ConversationId = null);

public sealed record Conversation(long Id, string Name)
{
    public bool IsMain => Id == 1;
}

public sealed class Plan
{
    public long Id { get; set; }
    public string Title { get; set; } = "";
    public string Notes { get; set; } = "";
    public string Mode { get; set; } = "none";
    public DateTime StartDate { get; set; } = DateTime.Today;
    public DateTime EndDate { get; set; } = DateTime.Today;
    public TimeSpan Time { get; set; } = new(9, 0, 0);
    public bool Completed { get; set; }
    public DateTime? LastReminder { get; set; }
    public string Summary => (Completed ? "已完成 · " : "") + (Mode == "none" ? "仅记录" : Mode == "once" ? $"{StartDate:yyyy-MM-dd} {Time:hh\\:mm} 单次提醒" : $"{StartDate:yyyy-MM-dd} 至 {EndDate:yyyy-MM-dd} 每天 {Time:hh\\:mm}");
    // Local wall-clock schedules follow the user's Windows time zone, including after travel.
    public DateTime? DueAt(DateTime now)
    {
        if (Completed || Mode == "none") return null;
        var day = Mode == "once" ? StartDate.Date : (now.Date < EndDate.Date ? now.Date : EndDate.Date);
        var due = day + Time;
        if (Mode == "daily" && due > now) due = due.AddDays(-1);
        return due.Date >= StartDate.Date && due <= now && (LastReminder == null || due > LastReminder) ? due : null;
    }
}
