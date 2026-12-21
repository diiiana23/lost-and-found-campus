using Microsoft.Data.Sqlite;
using System.Security.Claims;

public static class ClaimDecisionEndpoints
{
    public static void MapClaimDecisionEndpoints(
        this WebApplication app, string connectionString)
    {
        app.MapPut("/api/claims/{id:guid}/decision", async (
            Guid id,
            ClaimDecisionRequest request,
            HttpContext context) =>
        {
            if (request.Status is not ("Accepted" or "Rejected"))
            {
                return Results.BadRequest(new
                {
                    error = "Decizia nu este valida."
                });
            }

            var userId = context.User.FindFirstValue(
                ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(userId))
                return Results.Unauthorized();

            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync();

            using var transaction = db.BeginTransaction();

            string announcementId;
            string applicantId;
            string title;
            string status;
            string announcementStatus;

            await using (var read = db.CreateCommand())
            {
                read.Transaction = transaction;

                read.CommandText = """
                    SELECT
                        c.AnnouncementId,
                        c.ApplicantId,
                        a.Title,
                        c.Status,
                        a.Status
                    FROM Claims c
                    JOIN Announcements a
                        ON a.AnnouncementId = c.AnnouncementId
                    WHERE c.ClaimId = $id
                      AND a.AuthorId = $user
                      AND a.Type = 'Found';
                    """;

                read.Parameters.AddWithValue("$id", id.ToString());
                read.Parameters.AddWithValue("$user", userId);

                await using var reader = await read.ExecuteReaderAsync();

                if (!await reader.ReadAsync())
                {
                    return Results.NotFound(new
                    {
                        error = "Cererea nu exista sau nu o poti gestiona."
                    });
                }

                announcementId = reader.GetString(0);
                applicantId = reader.GetString(1);
                title = reader.GetString(2);
                status = reader.GetString(3);
                announcementStatus = reader.GetString(4);
            }

            if (status != "Pending" || announcementStatus != "Active")
            {
                return Results.Conflict(new
                {
                    error = "Cererea nu mai poate fi procesata. Reincarca revendicarile."
                });
            }

            await using (var update = db.CreateCommand())
            {
                update.Transaction = transaction;

                update.CommandText = """
                    UPDATE Claims
                    SET Status = $status
                    WHERE ClaimId = $id
                      AND Status = 'Pending'
                      AND (
                          $status = 'Rejected'
                          OR NOT EXISTS(
                              SELECT 1 FROM Claims
                              WHERE AnnouncementId = $announcement
                                AND Status = 'Accepted'
                          )
                      );
                    """;

                update.Parameters.AddWithValue("$status", request.Status);
                update.Parameters.AddWithValue("$id", id.ToString());
                update.Parameters.AddWithValue("$announcement", announcementId);

                if (await update.ExecuteNonQueryAsync() != 1)
                {
                    return Results.Conflict(new
                    {
                        error = "Exista deja o revendicare acceptata."
                    });
                }
            }

            var recipients = new List<(string UserId, string Message)>();

            recipients.Add((
                applicantId,
                request.Status == "Accepted"
                    ? "Revendicarea ta a fost acceptata pentru: " + title
                    : "Revendicarea ta a fost respinsa pentru: " + title
            ));

            if (request.Status == "Accepted")
            {
                await using var close = db.CreateCommand();
                close.Transaction = transaction;

                close.CommandText = """
                    UPDATE Claims
                    SET Status = 'Closed'
                    WHERE AnnouncementId = $announcement
                      AND Status = 'Pending'
                    RETURNING ApplicantId;
                    """;

                close.Parameters.AddWithValue(
                    "$announcement", announcementId);

                await using var reader = await close.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    recipients.Add((
                        reader.GetString(0),
                        "Revendicarea ta a fost inchisa: alta cerere a fost acceptata pentru: "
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
                    VALUES ($id, $user, $announcement, $message);
                    """;

                notification.Parameters.AddWithValue(
                    "$id", Guid.NewGuid().ToString());

                notification.Parameters.AddWithValue(
                    "$user", recipient.UserId);

                notification.Parameters.AddWithValue(
                    "$announcement", announcementId);

                notification.Parameters.AddWithValue(
                    "$message", recipient.Message);

                await notification.ExecuteNonQueryAsync();
            }

            transaction.Commit();

            return Results.Ok(new { status = request.Status });
        }).RequireAuthorization();
    }
}

public record ClaimDecisionRequest(string? Status);