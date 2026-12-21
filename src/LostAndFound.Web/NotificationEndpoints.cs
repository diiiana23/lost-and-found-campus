using Microsoft.Data.Sqlite;
using System.Security.Claims;

public static class NotificationEndpoints
{
    public static void MapNotificationEndpoints(
        this WebApplication app, string connectionString)
    {
        var api = app.MapGroup("/api/notifications")
            .RequireAuthorization();

        api.MapGet("", async (HttpContext context, int? page) =>
        {
            var userId = context.User.FindFirstValue(
                ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(userId))
                return Results.Unauthorized();

            var currentPage = page ?? 1;

            if (currentPage is < 1 or > 10000)
            {
                return Results.BadRequest(new
                {
                    error = "Pagina nu este valida."
                });
            }

            context.Response.Headers.CacheControl = "no-store";

            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync();

            await using var count = db.CreateCommand();

            count.CommandText = """
                SELECT COUNT(*) FROM Notifications
                WHERE RecipientId = $user AND IsRead = 0;
                """;

            count.Parameters.AddWithValue("$user", userId);

            var unreadCount = Convert.ToInt64(
                await count.ExecuteScalarAsync());

            await using var command = db.CreateCommand();

            command.CommandText = """
                SELECT NotificationId, Message, IsRead, CreatedAtUtc
                FROM Notifications
                WHERE RecipientId = $user
                ORDER BY CreatedAtUtc DESC, NotificationId DESC
                LIMIT 21 OFFSET $offset;
                """;

            command.Parameters.AddWithValue("$user", userId);
            command.Parameters.AddWithValue(
                "$offset", (currentPage - 1) * 20);

            var items = new List<object>();

            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                items.Add(new
                {
                    id = reader.GetString(0),
                    message = reader.GetString(1),
                    isRead = reader.GetInt64(2) != 0,
                    createdAtUtc = reader.GetString(3)
                });
            }

            var hasMore = items.Count > 20;

            if (hasMore)
                items.RemoveAt(20);

            return Results.Ok(new
            {
                items,
                unreadCount,
                page = currentPage,
                hasMore
            });
        });

        api.MapPut("/{id:guid}/read", async (
            Guid id, HttpContext context) =>
        {
            var userId = context.User.FindFirstValue(
                ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(userId))
                return Results.Unauthorized();

            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync();

            await using var command = db.CreateCommand();

            command.CommandText = """
                UPDATE Notifications
                SET IsRead = 1
                WHERE NotificationId = $id AND RecipientId = $user;
                """;

            command.Parameters.AddWithValue("$id", id.ToString());
            command.Parameters.AddWithValue("$user", userId);

            if (await command.ExecuteNonQueryAsync() != 1)
            {
                return Results.NotFound(new
                {
                    error = "Notificarea nu exista sau nu iti apartine."
                });
            }

            return Results.Ok(new { isRead = true });
        });
    }
}