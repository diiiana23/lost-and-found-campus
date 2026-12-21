using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Security.Claims;

public static class AnnouncementEndpoints
{
    public static void MapAnnouncementEndpoints(
        this WebApplication app,
        string connectionString)
    {
        var api = app.MapGroup("/api")
            .RequireAuthorization();

        // Categoriile si locatiile pentru formulare.
        api.MapGet("/lookups", async () =>
        {
            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync();

            var categories = new List<object>();
            var locations = new List<object>();

            await using (var command = db.CreateCommand())
            {
                command.CommandText =
                    "SELECT CategoryId, Name FROM Categories ORDER BY CategoryId;";

                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    categories.Add(new
                    {
                        id = reader.GetInt64(0),
                        name = reader.GetString(1)
                    });
                }
            }

            await using (var command = db.CreateCommand())
            {
                command.CommandText =
                    "SELECT LocationId, Name FROM Locations ORDER BY LocationId;";

                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    locations.Add(new
                    {
                        id = reader.GetInt64(0),
                        name = reader.GetString(1)
                    });
                }
            }

            return Results.Ok(new { categories, locations });
        });

        // Lista anunturilor active, cu filtre si paginare.
        api.MapGet("/announcements", async (
            HttpContext context,
            string? type,
            string? status,
            int? categoryId,
            int? locationId,
            int? page,
            bool? mine,
            string? publishedFrom,
            string? publishedTo) =>
        {
            var currentPage = page ?? 1;
            var selectedStatus = status ?? "Active";
            
            DateOnly? from = null;
            DateOnly? to = null;
            if (publishedFrom is not null)
            {
                if (!DateOnly.TryParseExact(publishedFrom, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
                    return Results.BadRequest(new { error = "Data de inceput nu este valida." });
                from = value;
            }
            if (publishedTo is not null)
            {
                if (!DateOnly.TryParseExact(publishedTo, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
                    return Results.BadRequest(new { error = "Data de sfarsit nu este valida." });
                to = value;
            }
            if (from > to)
                return Results.BadRequest(new { error = "Intervalul de publicare nu este valid." });

            if ((selectedStatus is not ("Active" or "Resolved" or "Hidden")) ||
              (type is not null && type is not ("Lost" or "Found")) ||
            categoryId is <= 0 ||
            locationId is <= 0 ||
            currentPage is < 1 or > 10000)
          {
            return Results.BadRequest(new
            {
              error = "Filtrele nu sunt valide."
            });
          }

            context.Response.Headers.CacheControl = "no-store";

            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync();

            await using var command = db.CreateCommand();

            command.CommandText = """
                SELECT
                    a.AnnouncementId,
                    a.Title,
                    a.Description,
                    a.Type,
                    a.EventDate,
                    c.Name,
                    l.Name,
                    u.DisplayName,
                    a.AuthorId,
                    a.CreatedAtUtc,
                    a.CategoryId,
                    a.LocationId,
                    (
                        a.Type = 'Found'
                        AND a.Status = 'Active'
                        AND a.AuthorId <> $user
                        AND NOT EXISTS(
                            SELECT 1 FROM Claims mine
                            WHERE mine.AnnouncementId = a.AnnouncementId
                              AND mine.ApplicantId = $user
                        )
                        AND NOT EXISTS(
                            SELECT 1 FROM Claims accepted
                            WHERE accepted.AnnouncementId = a.AnnouncementId
                              AND accepted.Status = 'Accepted'
                        )
                    ) AS CanClaim,
                    a.Status,
                    a.HiddenReason,
                    (a.PhotoBlobName IS NOT NULL) AS HasPhoto,
                    EXISTS(SELECT 1 FROM Claims accepted
                        WHERE accepted.AnnouncementId = a.AnnouncementId
                          AND accepted.Status = 'Accepted') AS HasAcceptedClaim
                FROM Announcements a
                JOIN Categories c ON c.CategoryId = a.CategoryId
                JOIN Locations l ON l.LocationId = a.LocationId
                JOIN Users u ON u.UserId = a.AuthorId
                WHERE a.Status = $status
                  AND ($mine = 0 OR a.AuthorId = $user)
                  AND (a.Status <> 'Hidden' OR a.AuthorId = $user OR $moderator = 1)
                  AND ($from IS NULL OR substr(a.CreatedAtUtc, 1, 10) >= $from)
                  AND ($to IS NULL OR substr(a.CreatedAtUtc, 1, 10) <= $to)
                  AND ($type IS NULL OR a.Type = $type)
                  AND ($category IS NULL OR a.CategoryId = $category)
                  AND ($location IS NULL OR a.LocationId = $location)
                ORDER BY a.CreatedAtUtc DESC, a.AnnouncementId DESC
                LIMIT 21 OFFSET $offset;
                """;

            command.Parameters.AddWithValue(
                "$type", (object?)type ?? DBNull.Value);

            command.Parameters.AddWithValue(
                "$category", (object?)categoryId ?? DBNull.Value);

            command.Parameters.AddWithValue(
                "$location", (object?)locationId ?? DBNull.Value);

            command.Parameters.AddWithValue(
                "$offset", (currentPage - 1) * 20);

            command.Parameters.AddWithValue(
                "$user",
                (object?)context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? DBNull.Value);

            command.Parameters.AddWithValue("$status", selectedStatus);
            command.Parameters.AddWithValue("$mine", mine == true ? 1 : 0);
            command.Parameters.AddWithValue("$moderator", context.User.IsInRole("Moderator") ? 1 : 0);
            command.Parameters.AddWithValue("$from", (object?)from?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? DBNull.Value);
            command.Parameters.AddWithValue("$to", (object?)to?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? DBNull.Value);
            var items = new List<object>();

            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                items.Add(new
                {
                    id = reader.GetString(0),
                    title = reader.GetString(1),
                    description = reader.GetString(2),
                    type = reader.GetString(3),
                    eventDate = reader.GetString(4),
                    category = reader.GetString(5),
                    location = reader.GetString(6),
                    author = reader.GetString(7),
                    isMine = reader.GetString(8) ==
                        context.User.FindFirstValue(
                            ClaimTypes.NameIdentifier),
                    createdAtUtc = reader.GetString(9),
                    categoryId = reader.GetInt64(10),
                    locationId = reader.GetInt64(11),
                    canClaim = reader.GetInt64(12) == 1,
                    status = reader.GetString(13),
                    hiddenReason = reader.IsDBNull(14)
                        ? null
                        : reader.GetString(14),
                    hasPhoto = reader.GetInt64(15) == 1,
                    hasAcceptedClaim = reader.GetInt64(16) == 1
                });
            }

            var hasMore = items.Count > 20;

            if (hasMore)
                items.RemoveAt(20);

            return Results.Ok(new
            {
                items,
                page = currentPage,
                hasMore
            });
        });

        // Publicarea unui anunt de catre utilizatorul autentificat.
        api.MapPost("/announcements", async (
            CreateAnnouncementRequest request,
            HttpContext context) =>
        {
            var title = request.Title?.Trim() ?? "";
            var description = request.Description?.Trim() ?? "";

            if (title.Length is < 1 or > 150 ||
                description.Length is < 1 or > 2000)
            {
                return Results.BadRequest(new
                {
                    error = "Titlul: 1-150 caractere. Descrierea: 1-2000 caractere."
                });
            }

            if (request.Type is not ("Lost" or "Found"))
            {
                return Results.BadRequest(new
                {
                    error = "Alege Pierdut sau Gasit."
                });
            }

            if (!DateOnly.TryParseExact(
                request.EventDate,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
            {
                return Results.BadRequest(new
                {
                    error = "Data nu este valida."
                });
            }

            var authorId = context.User.FindFirstValue(
                ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(authorId))
                return Results.Unauthorized();

            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync();

            await using var check = db.CreateCommand();

            check.CommandText = """
                SELECT
                    EXISTS(
                        SELECT 1 FROM Categories
                        WHERE CategoryId = $category
                    )
                    AND EXISTS(
                        SELECT 1 FROM Locations
                        WHERE LocationId = $location
                    )
                    AND EXISTS(
                        SELECT 1 FROM Users
                        WHERE UserId = $author
                    );
                """;

            check.Parameters.AddWithValue("$category", request.CategoryId);
            check.Parameters.AddWithValue("$location", request.LocationId);
            check.Parameters.AddWithValue("$author", authorId);

            if (Convert.ToInt64(await check.ExecuteScalarAsync()) != 1)
            {
                return Results.BadRequest(new
                {
                    error = "Categoria, locatia sau contul nu este valid."
                });
            }

            using var transaction = db.BeginTransaction();

            var id = Guid.NewGuid().ToString();

            await using var command = db.CreateCommand();
            command.Transaction = transaction;

            command.CommandText = """
                INSERT INTO Announcements
                (
                    AnnouncementId,
                    AuthorId,
                    CategoryId,
                    LocationId,
                    Title,
                    Description,
                    Type,
                    EventDate
                )
                VALUES
                (
                    $id,
                    $author,
                    $category,
                    $location,
                    $title,
                    $description,
                    $type,
                    $date
                );
                """;

            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$author", authorId);
            command.Parameters.AddWithValue("$category", request.CategoryId);
            command.Parameters.AddWithValue("$location", request.LocationId);
            command.Parameters.AddWithValue("$title", title);
            command.Parameters.AddWithValue("$description", description);
            command.Parameters.AddWithValue("$type", request.Type);

            command.Parameters.AddWithValue(
                "$date",
                date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

            await command.ExecuteNonQueryAsync();

            if (request.Type == "Found")
            {
                await FollowedLocationEndpoints.NotifyFollowersAsync(
                    db,
                    transaction,
                    id,
                    authorId,
                    request.LocationId,
                    title);
            }

            transaction.Commit();

            return Results.Json(new { id }, statusCode: 201);
        });
    }
}

public record CreateAnnouncementRequest(
    string? Title,
    string? Description,
    string? Type,
    string? EventDate,
    int CategoryId,
    int LocationId);