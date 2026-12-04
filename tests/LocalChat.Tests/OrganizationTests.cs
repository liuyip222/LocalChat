using System.IO;
using LocalChat;
using Microsoft.Data.Sqlite;

internal static class OrganizationTests
{
    internal static async Task Run(string root, Action<bool, string> check)
    {
        var settingsJson = System.Text.Json.JsonSerializer.Serialize(new Settings { SidebarWidth = 285 });
        check(System.Text.Json.JsonSerializer.Deserialize<Settings>(settingsJson)!.SidebarWidth == 285,
            "custom sidebar width round-trips through settings without touching user configuration");
        var path = Path.Combine(root, "organization");
        Directory.CreateDirectory(path);
        // Exercise a populated version-1 database, not just a fresh install.
        using (var db = new SqliteConnection($"Data Source={Path.Combine(path, "localchat.db")};Pooling=False"))
        {
            db.Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "CREATE TABLE messages(id INTEGER PRIMARY KEY AUTOINCREMENT,text TEXT NOT NULL,created_at TEXT NOT NULL,updated_at TEXT); INSERT INTO messages(text,created_at) VALUES('旧记录','2026-01-01T00:00:00.0000000Z'); PRAGMA user_version=1";
            cmd.ExecuteNonQuery();
        }
        var store = new ChatStore(path);
        check(store.GetConversations().Single() == new Conversation(1, "主会话"), "legacy database gains a fixed main conversation");
        check(store.Query(new()).Single() is { Text: "旧记录", ConversationId: 1 }, "legacy messages survive the populated database upgrade");
        var work = store.SaveConversation("工作");
        var life = store.SaveConversation("生活");
        var file = Path.Combine(root, "主题附件.txt");
        File.WriteAllText(file, "file content");
        var workId = await store.SendAsync("工作资料", [new(file, "主题附件.txt")], conversationId: work);
        var lifeId = await store.SendAsync("生活资料", [], conversationId: life);
        check(store.Query(new()).Count == 3 && store.Query(new()).Select(m => m.Id).Distinct().Count() == 3, "main timeline aggregates without duplicating messages");
        check(store.Query(new(ConversationId: work)).Single().Id == workId, "topic timeline isolates its own messages and attachments");
        check(store.Query(new("生活", ConversationId: work)).Count == 0 && store.Query(new("生活")).Single().Id == lifeId, "search scope differs between main and topic");
        check(store.Query(new("主题附件", Kind: "file", ConversationId: work)).Count == 1, "topic filename and attachment-type search combine");
        var original = store.Query(new(ConversationId: work)).Single().Attachments.Single().FullPath;
        store.Edit(workId, "更新资料");
        check(store.Query(new("更新")).Single().Id == workId && store.Query(new("更新", ConversationId: work)).Count == 1, "editing in either view changes the single stored message");
        store.SaveConversation("项目资料", work);
        check(store.Query(new(ConversationId: work)).Single().ConversationName == "项目资料", "renaming updates source labels");
        foreach (var operation in new Action[] { () => store.SaveConversation("改名", 1), () => store.DeleteConversation(1), () => store.SaveConversation(" ") })
        {
            var rejected = false; try { operation(); } catch (ArgumentException) { rejected = true; }
            check(rejected, "main conversation protections and empty-name validation");
        }
        for (var i = 0; i < 65; i++) await store.SendAsync("分页" + i, [], conversationId: work);
        var latest = store.Query(new(ConversationId: work));
        var older = store.Query(new(ConversationId: work), latest[0].Id);
        check(latest.Count == 60 && older.Count == 6 && !latest.Any(m => m.ConversationId != work), "topic pagination remains scoped");
        store.DeleteConversation(work);
        check(store.Query(new(ConversationId: work)).Count == 0 && store.Query(new("更新")).Single().ConversationId == 1 && File.Exists(original), "deleting a topic preserves history and original attachments in main");
        check(new ChatStore(path).GetConversations().Count == 2, "schema upgrade is idempotent on restart");

        var day = new DateTime(2026, 12, 3);
        var plan = new Plan { Title = "喝水", Mode = "daily", StartDate = day, EndDate = day.AddDays(2), Time = new(9, 30, 0) };
        check(plan.DueAt(day.AddHours(9)) == null, "daily reminder does not fire before the first scheduled time");
        check(plan.DueAt(day.AddHours(10)) == day.AddHours(9.5), "daily reminder fires after the scheduled minute");
        plan.LastReminder = day.AddHours(9.5);
        check(plan.DueAt(day.AddHours(12)) == null, "acknowledged occurrence is not repeated");
        check(plan.DueAt(day.AddDays(1).AddHours(10)) == day.AddDays(1).AddHours(9.5), "daily schedule advances to the next day");
        check(plan.DueAt(day.AddDays(8)) == day.AddDays(2).AddHours(9.5), "offline catch-up uses only the latest occurrence within the inclusive end date");
        plan.Completed = true;
        check(plan.DueAt(day.AddDays(1).AddHours(10)) == null, "completed plan never reminds");
        plan.Completed = false;
        store.SavePlan(plan);
        var loaded = new ChatStore(path).GetPlans().Single();
        check(loaded.Title == "喝水" && loaded.LastReminder == plan.LastReminder && loaded.Time == plan.Time, "plan and reminder acknowledgement persist across restart");
        loaded.Mode = "once"; loaded.LastReminder = null;
        check(loaded.DueAt(day.AddHours(9)) == null && loaded.DueAt(day.AddDays(10)) == day.AddHours(9.5), "one-time reminder supports overdue catch-up");
        loaded.LastReminder = day.AddHours(9.5);
        check(loaded.DueAt(day.AddDays(10)) == null, "one-time reminder is acknowledged only once");
        loaded.Mode = "none"; loaded.LastReminder = null;
        check(loaded.DueAt(day.AddDays(10)) == null, "record-only plans do not remind");
        store.SavePlan(loaded);
        check(store.GetPlans().Single().Mode == "none", "plans can switch to record-only mode");
        var migrated = await store.MigrateAsync(Path.Combine(root, "organization-migrated"));
        check(migrated.GetPlans().Single().Id == plan.Id && migrated.GetConversations().Count == 2 && migrated.Query(new("生活")).Single().ConversationId == life, "data-directory migration includes plans and conversations");
        store.DeletePlan(plan.Id);
        check(store.GetPlans().Count == 0, "plan deletion persists");
    }
}
