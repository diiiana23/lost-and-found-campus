using Microsoft.Data.Sqlite;

public static class ModerationEndpoints
{
    public static void MapModerationEndpoints(
        this WebApplication app, string connectionString)
    {
        app.MapPut("/api/announcements/{id:guid}/hide", async (
            Guid id, HideAnnouncementRequest request) =>
        {
            var reason = request.Reason?.Trim() ?? "";

            if (reason.Length is < 1 or > 1000)
            {
                return Results.BadRequest(new
                {
                    error = "Motivul trebuie sa aiba intre 1 si 1000 de caractere."
                });
            }

            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync();

            using var transaction = db.BeginTransaction();

            string title;
            string authorId;

            await using (var update = db.CreateCommand())
            {
                update.Transaction = transaction;

                update.CommandText = """
                    UPDATE Announcements
                    SET Status = 'Hidden', HiddenReason = $reason
                    WHERE AnnouncementId = $id
                      AND Status IN ('Active', 'Resolved')
                    RETURNING Title, AuthorId;
                    """;

                update.Parameters.AddWithValue("$id", id.ToString());
                update.Parameters.AddWithValue("$reason", reason);

                await using var reader = await update.ExecuteReaderAsync();

                if (!await reader.ReadAsync())
                {
                    return Results.Conflict(new
                    {
                        error = "Anuntul nu exista sau este deja ascuns."
                    });
                }

                title = reader.GetString(0);
                authorId = reader.GetString(1);

                while (await reader.ReadAsync()) { }
            }

            var recipients = new List<(string UserId, string Message)>();

            recipients.Add((
                authorId,
                "Anuntul tau a fost ascuns: " + title +
                ". Motiv: " + reason
            ));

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
                {
                    recipients.Add((
                        reader.GetString(0),
                        "Revendicarea ta a fost inchisa: anunt ascuns de moderator - "
                            + title
                    ));
                }
            }

            foreach (var recipient in recipients)
            {
                await using var notification = db.CreateCommand();
                notification.Transaction = transaction;

                notification.CommandText = """
                    INSERT INTO NotificationOutbox
                    (NotificationId, RecipientId, AnnouncementId, Message)
                    VALUES ($notification, $user, $announcement, $message);
                    """;

                notification.Parameters.AddWithValue(
                    "$notification", Guid.NewGuid().ToString());

                notification.Parameters.AddWithValue(
                    "$user", recipient.UserId);

                notification.Parameters.AddWithValue(
                    "$announcement", id.ToString());

                notification.Parameters.AddWithValue(
                    "$message", recipient.Message);

                await notification.ExecuteNonQueryAsync();
            }

            transaction.Commit();

            return Results.Ok(new { message = "Anunt ascuns." });
        }).RequireAuthorization(
            policy => policy.RequireRole("Moderator"));
    }
}

public record HideAnnouncementRequest(string? Reason);