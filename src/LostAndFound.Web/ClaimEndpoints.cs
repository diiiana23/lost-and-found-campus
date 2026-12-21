using Microsoft.Data.Sqlite;
using System.Security.Claims;

public static class ClaimEndpoints
{
    public static void MapClaimEndpoints(
        this WebApplication app, string connectionString)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapPost("/announcements/{id:guid}/claims", async (
            Guid id,
            CreateClaimRequest request,
            HttpContext context) =>
        {
            var userId = context.User.FindFirstValue(
                ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(userId))
                return Results.Unauthorized();

            var details = request.Details?.Trim() ?? "";

            if (details.Length is < 1 or > 2000)
            {
                return Results.BadRequest(new
                {
                    error = "Detaliile trebuie sa aiba intre 1 si 2000 de caractere."
                });
            }

            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync();

            using var transaction = db.BeginTransaction();

            try
            {
                var claimId = Guid.NewGuid().ToString();

                await using var command = db.CreateCommand();
                command.Transaction = transaction;

                command.CommandText = """
                    INSERT INTO Claims
                    (ClaimId, AnnouncementId, ApplicantId, Details)
                    SELECT $claim, a.AnnouncementId, $user, $details
                    FROM Announcements a
                    WHERE a.AnnouncementId = $id
                      AND a.Type = 'Found'
                      AND a.Status = 'Active'
                      AND a.AuthorId <> $user
                      AND NOT EXISTS(
                          SELECT 1 FROM Claims c
                          WHERE c.AnnouncementId = a.AnnouncementId
                            AND c.Status = 'Accepted'
                      );
                    """;

                command.Parameters.AddWithValue("$claim", claimId);
                command.Parameters.AddWithValue("$user", userId);
                command.Parameters.AddWithValue("$details", details);
                command.Parameters.AddWithValue("$id", id.ToString());

                if (await command.ExecuteNonQueryAsync() != 1)
                {
                    transaction.Rollback();

                    return Results.Conflict(new
                    {
                        error = "Anuntul nu poate primi aceasta revendicare."
                    });
                }

                await using var notification = db.CreateCommand();
                notification.Transaction = transaction;

                notification.CommandText = """
                    INSERT INTO NotificationOutbox
                    (NotificationId, RecipientId, AnnouncementId, Message)
                    SELECT
                        $notification,
                        AuthorId,
                        AnnouncementId,
                        'Ai primit o revendicare pentru: ' || Title
                    FROM Announcements
                    WHERE AnnouncementId = $id;
                    """;

                notification.Parameters.AddWithValue(
                    "$notification", Guid.NewGuid().ToString());

                notification.Parameters.AddWithValue("$id", id.ToString());

                await notification.ExecuteNonQueryAsync();

                transaction.Commit();

                return Results.Json(
                    new { id = claimId, status = "Pending" },
                    statusCode: 201);
            }
            catch (SqliteException ex) when (
                ex.SqliteExtendedErrorCode is 2067 or 1555)
            {
                transaction.Rollback();

                return Results.Conflict(new
                {
                    error = "Ai trimis deja o revendicare pentru acest anunt."
                });
            }
        });

        api.MapGet("/announcements/{id:guid}/claims", async (
            Guid id, HttpContext context) =>
        {
            var userId = context.User.FindFirstValue(
                ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(userId))
                return Results.Unauthorized();

            context.Response.Headers.CacheControl = "no-store";

            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync();

            await using var command = db.CreateCommand();

            command.CommandText = """
                SELECT
                    c.ClaimId,
                    u.DisplayName,
                    c.Details,
                    c.Status,
                    c.CreatedAtUtc
                FROM Claims c
                JOIN Announcements a
                    ON a.AnnouncementId = c.AnnouncementId
                JOIN Users u
                    ON u.UserId = c.ApplicantId
                WHERE a.AnnouncementId = $id
                  AND (
                      a.AuthorId = $user
                      OR c.ApplicantId = $user
                      OR $moderator = 1
                  )
                ORDER BY c.CreatedAtUtc DESC, c.ClaimId DESC;
                """;

            command.Parameters.AddWithValue("$id", id.ToString());
            command.Parameters.AddWithValue("$user", userId);

            command.Parameters.AddWithValue(
                "$moderator",
                context.User.IsInRole("Moderator") ? 1 : 0);

            var items = new List<object>();

            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                items.Add(new
                {
                    id = reader.GetString(0),
                    applicant = reader.GetString(1),
                    details = reader.GetString(2),
                    status = reader.GetString(3),
                    createdAtUtc = reader.GetString(4)
                });
            }

            return Results.Ok(new { items });
        });
    }
}

public record CreateClaimRequest(string? Details);