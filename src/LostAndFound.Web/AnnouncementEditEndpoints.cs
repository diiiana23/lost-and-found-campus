using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Security.Claims;

public static class AnnouncementEditEndpoints
{
    public static void MapAnnouncementEditEndpoints(
        this WebApplication app, string connectionString)
    {
        app.MapPut("/api/announcements/{id:guid}", async (
            Guid id,
            CreateAnnouncementRequest request,
            HttpContext context) =>
        {
            var authorId = context.User.FindFirstValue(
                ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(authorId))
                return Results.Unauthorized();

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
                    );
                """;

            check.Parameters.AddWithValue("$category", request.CategoryId);
            check.Parameters.AddWithValue("$location", request.LocationId);

            if (Convert.ToInt64(await check.ExecuteScalarAsync()) != 1)
            {
                return Results.BadRequest(new
                {
                    error = "Categoria sau locatia nu este valida."
                });
            }

            await using var command = db.CreateCommand();

            command.CommandText = """
                UPDATE Announcements
                SET
                    Title = $title,
                    Description = $description,
                    Type = $type,
                    EventDate = $date,
                    CategoryId = $category,
                    LocationId = $location
                WHERE AnnouncementId = $id
                  AND AuthorId = $author
                  AND Status = 'Active'
                  AND (
                      Type = $type
                      OR NOT EXISTS(
                          SELECT 1 FROM Claims
                          WHERE AnnouncementId = $id
                      )
                  );
                """;

            command.Parameters.AddWithValue("$id", id.ToString());
            command.Parameters.AddWithValue("$author", authorId);
            command.Parameters.AddWithValue("$title", title);
            command.Parameters.AddWithValue("$description", description);
            command.Parameters.AddWithValue("$type", request.Type);
            command.Parameters.AddWithValue("$category", request.CategoryId);
            command.Parameters.AddWithValue("$location", request.LocationId);

            command.Parameters.AddWithValue(
                "$date",
                date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

            if (await command.ExecuteNonQueryAsync() == 1)
            {
                return Results.Ok(new
                {
                    message = "Anunt actualizat."
                });
            }

            await using var state = db.CreateCommand();

            state.CommandText = """
                SELECT AuthorId FROM Announcements
                WHERE AnnouncementId = $id;
                """;

            state.Parameters.AddWithValue("$id", id.ToString());

            var owner = await state.ExecuteScalarAsync() as string;

            if (owner is null || owner != authorId)
            {
                return Results.NotFound(new
                {
                    error = "Anuntul nu exista sau nu iti apartine."
                });
            }

            return Results.Conflict(new
            {
                error = "Anuntul nu mai este activ sau are revendicari si nu ii poti schimba tipul."
            });
        }).RequireAuthorization();
    }
}