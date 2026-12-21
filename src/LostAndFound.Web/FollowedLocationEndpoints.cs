using Microsoft.Data.Sqlite;
using System.Security.Claims;

public static class FollowedLocationEndpoints
{
    public static void MapFollowedLocationEndpoints(
        this WebApplication app, string connectionString)
    {
        var api = app.MapGroup("/api/followed-locations")
            .RequireAuthorization();

        api.MapGet("", async (HttpContext context) =>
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
                SELECT l.LocationId, l.Name, EXISTS(
                    SELECT 1 FROM FollowedLocations f
                    WHERE f.LocationId = l.LocationId
                      AND f.UserId = $user
                )
                FROM Locations l
                ORDER BY l.LocationId;
                """;

            command.Parameters.AddWithValue("$user", userId);

            var items = new List<object>();

            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                items.Add(new
                {
                    id = reader.GetInt64(0),
                    name = reader.GetString(1),
                    isFollowed = reader.GetInt64(2) == 1
                });
            }

            return Results.Ok(new { items });
        });

        api.MapPut("", async (
            FollowedLocationsRequest request,
            HttpContext context) =>
        {
            var userId = context.User.FindFirstValue(
                ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(userId))
                return Results.Unauthorized();

            if (request.LocationIds is null ||
                request.LocationIds.Length > 100)
            {
                return Results.BadRequest(new
                {
                    error = "Lista de locatii nu este valida."
                });
            }

            var ids = request.LocationIds.Distinct().ToArray();

            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync();

            using var transaction = db.BeginTransaction();

            await using var clear = db.CreateCommand();
            clear.Transaction = transaction;
            clear.CommandText = """
                DELETE FROM FollowedLocations
                WHERE UserId = $user;
                """;

            clear.Parameters.AddWithValue("$user", userId);

            await clear.ExecuteNonQueryAsync();

            foreach (var id in ids)
            {
                await using var insert = db.CreateCommand();
                insert.Transaction = transaction;

                insert.CommandText = """
                    INSERT INTO FollowedLocations (UserId, LocationId)
                    SELECT $user, LocationId
                    FROM Locations
                    WHERE LocationId = $location;
                    """;

                insert.Parameters.AddWithValue("$user", userId);
                insert.Parameters.AddWithValue("$location", id);

                if (await insert.ExecuteNonQueryAsync() != 1)
                {
                    return Results.BadRequest(new
                    {
                        error = "Una dintre locatii nu exista."
                    });
                }
            }

            transaction.Commit();

            return Results.Ok(new { count = ids.Length });
        });
    }

    public static async Task NotifyFollowersAsync(
        SqliteConnection db,
        SqliteTransaction transaction,
        string announcementId,
        string authorId,
        int locationId,
        string title)
    {
        var recipients = new List<string>();

        await using (var read = db.CreateCommand())
        {
            read.Transaction = transaction;

            read.CommandText = """
                SELECT UserId FROM FollowedLocations
                WHERE LocationId = $location
                  AND UserId <> $author;
                """;

            read.Parameters.AddWithValue("$location", locationId);
            read.Parameters.AddWithValue("$author", authorId);

            await using var reader = await read.ExecuteReaderAsync();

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
                VALUES ($id, $user, $announcement, $message);
                """;

            notification.Parameters.AddWithValue(
                "$id", Guid.NewGuid().ToString());

            notification.Parameters.AddWithValue("$user", recipient);
            notification.Parameters.AddWithValue(
                "$announcement", announcementId);

            notification.Parameters.AddWithValue(
                "$message",
                "Obiect gasit intr-o locatie urmarita: " + title);

            await notification.ExecuteNonQueryAsync();
        }
    }
}

public record FollowedLocationsRequest(int[]? LocationIds);