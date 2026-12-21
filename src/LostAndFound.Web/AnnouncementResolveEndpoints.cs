using Microsoft.Data.Sqlite;
using System.Security.Claims;

public static class AnnouncementResolveEndpoints
{
    public static void MapAnnouncementResolveEndpoints(
        this WebApplication app, string connectionString)
    {
        app.MapPut("/api/announcements/{id:guid}/resolve", async (
            Guid id, HttpContext context) =>
        {
            var userId = context.User.FindFirstValue(
                ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(userId))
                return Results.Unauthorized();

            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync();

            using var transaction = db.BeginTransaction();

            await using var update = db.CreateCommand();
            update.Transaction = transaction;

            update.CommandText = """
                UPDATE Announcements
                SET Status = 'Resolved'
                WHERE AnnouncementId = $id
                  AND AuthorId = $user
                  AND Status = 'Active';
                """;

            update.Parameters.AddWithValue("$id", id.ToString());
            update.Parameters.AddWithValue("$user", userId);

            if (await update.ExecuteNonQueryAsync() != 1)
            {
                return Results.Conflict(new
                {
                    error = "Anuntul nu iti apartine sau nu mai este activ."
                });
            }

            var recipients = new List<string>();

            await using (var close = db.CreateCommand())
            {
                close.Transaction = transaction;

                close.CommandText = """
                    UPDATE Claims
                    SET Status = 'Closed'
                    WHERE AnnouncementId = $id
                      AND Status = 'Pending'
                    RETURNING ApplicantId;
                    """;

                close.Parameters.AddWithValue("$id", id.ToString());

                await using var reader = await close.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                    recipients.Add(reader.GetString(0));
            }

            foreach (var recipient in recipients)
            {
                await using var notification = db.CreateCommand();
                notification.Transaction = transaction;

                notification.CommandText = """
                    INSERT INTO NotificationOutbox
                    (NotificationId, RecipientId, AnnouncementId, Message)
                    SELECT
                        $notification,
                        $user,
                        AnnouncementId,
                        'Revendicarea ta a fost inchisa: anunt rezolvat - ' || Title
                    FROM Announcements
                    WHERE AnnouncementId = $id;
                    """;

                notification.Parameters.AddWithValue(
                    "$notification", Guid.NewGuid().ToString());

                notification.Parameters.AddWithValue("$user", recipient);
                notification.Parameters.AddWithValue("$id", id.ToString());

                await notification.ExecuteNonQueryAsync();
            }

            transaction.Commit();

            return Results.Ok(new
            {
                message = "Anunt marcat ca rezolvat."
            });
        }).RequireAuthorization();
    }
}