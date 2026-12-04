using System.Text.Json;

namespace LocalChat;

public sealed partial class ChatStore
{
    public List<Conversation> GetConversations()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id,name FROM conversations ORDER BY id";
        using var reader = cmd.ExecuteReader();
        var list = new List<Conversation>();
        while (reader.Read()) list.Add(new(reader.GetInt64(0), reader.GetString(1)));
        return list;
    }

    public long SaveConversation(string name, long? id = null)
    {
        if (id == 1) throw new ArgumentException("主会话不能改名。");
        name = name.Trim();
        if (name.Length is 0 or > 60) throw new ArgumentException("会话名称须为 1–60 个字符。");
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = id == null ? "INSERT INTO conversations(name) VALUES($name); SELECT last_insert_rowid();" : "UPDATE conversations SET name=$name WHERE id=$id; SELECT $id;";
        cmd.Parameters.AddWithValue("$name", name);
        if (id != null) cmd.Parameters.AddWithValue("$id", id.Value);
        return (long)cmd.ExecuteScalar()!;
    }

    // Removing a topic never destroys its messages or attachments.
    public void DeleteConversation(long id)
    {
        if (id == 1) throw new ArgumentException("主会话不能删除。");
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE messages SET conversation_id=1 WHERE conversation_id=$id; DELETE FROM conversations WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    public List<Plan> GetPlans()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id,payload FROM plans ORDER BY id DESC";
        using var reader = cmd.ExecuteReader();
        var list = new List<Plan>();
        while (reader.Read())
        {
            var plan = JsonSerializer.Deserialize<Plan>(reader.GetString(1))!;
            plan.Id = reader.GetInt64(0);
            list.Add(plan);
        }
        return list;
    }

    public void SavePlan(Plan plan)
    {
        plan.Title = plan.Title.Trim();
        if (plan.Title.Length is 0 or > 200) throw new ArgumentException("计划名称须为 1–200 个字符。");
        if (plan.Mode is not ("none" or "once" or "daily")) throw new ArgumentException("提醒类型无效。");
        if (plan.Time < TimeSpan.Zero || plan.Time >= TimeSpan.FromDays(1)) throw new ArgumentException("提醒时间无效。");
        if (plan.Mode == "daily" && plan.EndDate.Date < plan.StartDate.Date) throw new ArgumentException("结束日期不能早于开始日期。");
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = plan.Id == 0 ? "INSERT INTO plans(payload) VALUES($payload); SELECT last_insert_rowid();" : "UPDATE plans SET payload=$payload WHERE id=$id; SELECT $id;";
        cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(plan));
        if (plan.Id != 0) cmd.Parameters.AddWithValue("$id", plan.Id);
        plan.Id = (long)cmd.ExecuteScalar()!;
    }

    public void DeletePlan(long id)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM plans WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }
}
