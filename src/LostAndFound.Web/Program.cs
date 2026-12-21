using Microsoft.Data.Sqlite;

var builder = WebApplication.CreateBuilder(args);

var databasePath = Path.Combine(
    builder.Environment.ContentRootPath,
    "App_Data",
    "lostfound.db");

var connectionString = new SqliteConnectionStringBuilder
{
    DataSource = databasePath,
    Mode = SqliteOpenMode.ReadWrite,
    ForeignKeys = true
}.ToString();

var app = builder.Build();

app.MapGet("/", () => "Lost & Found Campus");

if (app.Environment.IsDevelopment())
{
    app.MapGet("/api/health/database", async () =>
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                (SELECT COUNT(*) FROM Categories),
                (SELECT COUNT(*) FROM Locations);
            """;

        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();

        return Results.Ok(new
        {
            status = "ok",
            categories = reader.GetInt64(0),
            locations = reader.GetInt64(1)
        });
    });
}

app.Run();