using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using System.Security.Claims;

public static class PhotoEndpoints
{
    public static void MapPhotoEndpoints(
        this WebApplication app, string connectionString)
    {
        var api = app.MapGroup("/api/announcements")
            .RequireAuthorization();

        api.MapPost("/{id:guid}/photo", async Task<IResult> (
            Guid id,
            HttpContext context,
            BlobContainerClient container,
            ILoggerFactory loggerFactory) =>
        {
            var userId = context.User.FindFirstValue(
                ClaimTypes.NameIdentifier);

            if (string.IsNullOrEmpty(userId))
                return Results.Unauthorized();

            var logger = loggerFactory.CreateLogger("Photos");
            var ct = context.RequestAborted;

            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync(ct);

            string? oldName;

            await using (var read = db.CreateCommand())
            {
                read.CommandText = """
                    SELECT PhotoBlobName FROM Announcements
                    WHERE AnnouncementId = $id
                      AND AuthorId = $user
                      AND Status = 'Active';
                    """;

                read.Parameters.AddWithValue("$id", id.ToString());
                read.Parameters.AddWithValue("$user", userId);

                await using var reader = await read.ExecuteReaderAsync(ct);

                if (!await reader.ReadAsync(ct))
                {
                    return Results.NotFound(new
                    {
                        error = "Anuntul nu iti apartine sau nu mai este activ."
                    });
                }

                oldName = reader.IsDBNull(0)
                    ? null
                    : reader.GetString(0);
            }

            if (!context.Request.HasFormContentType)
            {
                return Results.BadRequest(new
                {
                    error = "Trimite fotografia prin formular."
                });
            }

            try
            {
                var form = await context.Request.ReadFormAsync(ct);
                var file = form.Files.GetFile("photo");

                if (form.Files.Count != 1 ||
                    file is null ||
                    file.Length is <= 0 or > 5 * 1024 * 1024)
                {
                    return Results.BadRequest(new
                    {
                        error = "Alege o singura fotografie, de maximum 5 MB."
                    });
                }

                await using var input = new MemoryStream();
                await file.CopyToAsync(input, ct);
                logger.LogInformation("Fotografie: verific imaginea.");
                using var data = SKData.CreateCopy(input.ToArray());
                using var codec = SKCodec.Create(data);

                if (codec is null ||
                    codec.EncodedFormat is not (
                        SKEncodedImageFormat.Jpeg or
                        SKEncodedImageFormat.Png))
                {
                    return Results.BadRequest(new
                    {
                        error = "Sunt acceptate doar imagini JPEG sau PNG."
                    });
                }

                if (codec.Info.Width > 4096 ||
                    codec.Info.Height > 4096)
                {
                    return Results.BadRequest(new
                    {
                        error = "Fotografia trebuie sa aiba maximum 4096 x 4096 pixeli."
                    });
                }

                using var bitmap = SKBitmap.Decode(codec);

                if (bitmap is null)
                {
                    return Results.BadRequest(new
                    {
                        error = "Fotografia este deteriorata."
                    });
                }

                var png = codec.EncodedFormat == SKEncodedImageFormat.Png;

                using var image = SKImage.FromBitmap(bitmap);
                using var encoded = image.Encode(
                    png ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg,
                    85);

                if (encoded is null || encoded.Size > 10 * 1024 * 1024)
                {
                    return Results.BadRequest(new
                    {
                        error = "Fotografia nu poate fi procesata sau este prea mare."
                    });
                }

                using var output = encoded.AsStream();

                var name =
                    $"{id:D}/{Guid.NewGuid():N}.{(png ? "png" : "jpg")}";

                var blob = container.GetBlobClient(name);
                var linked = false;

                try
                {
                    logger.LogInformation("Fotografie: incep transferul catre Azure.");
                    await blob.UploadAsync(
                        output,
                        new BlobUploadOptions
                        {
                            HttpHeaders = new BlobHttpHeaders
                            {
                                ContentType = png
                                    ? "image/png"
                                    : "image/jpeg"
                            },
                            Conditions = new BlobRequestConditions
                            {
                                IfNoneMatch = ETag.All
                            }
                        },
                        ct);

                    await using var update = db.CreateCommand();

                    update.CommandText = """
                        UPDATE Announcements
                        SET PhotoBlobName = $name
                        WHERE AnnouncementId = $id
                          AND AuthorId = $user
                          AND Status = 'Active'
                          AND (
                              PhotoBlobName = $old
                              OR (PhotoBlobName IS NULL AND $old IS NULL)
                          );
                        """;

                    update.Parameters.AddWithValue("$name", name);
                    update.Parameters.AddWithValue("$id", id.ToString());
                    update.Parameters.AddWithValue("$user", userId);
                    update.Parameters.AddWithValue(
                        "$old", (object?)oldName ?? DBNull.Value);

                    if (await update.ExecuteNonQueryAsync() != 1)
                    {
                        return Results.Conflict(new
                        {
                            error = "Anuntul a fost modificat intre timp. Reincarca pagina."
                        });
                    }

                    linked = true;
                }
                finally
                {
                    if (!linked)
                        await CleanupAsync(blob, logger);
                }

                if (oldName is not null)
                {
                    await CleanupAsync(
                        container.GetBlobClient(oldName), logger);
                }

                return Results.Ok(new
                {
                    message = "Fotografie salvata."
                });
            }
            catch (Exception ex) when (
                ex is InvalidDataException or NotSupportedException)
            {
                return Results.BadRequest(new
                {
                    error = "Fisierul nu este o imagine JPEG/PNG valida."
                });
            }
            catch (Exception ex) when (
                ex is RequestFailedException or
                AuthenticationFailedException or
                CredentialUnavailableException)
            {
                logger.LogWarning(
                    ex, "Incarcarea fotografiei in Azure a esuat.");

                return Results.Json(new
                {
                    error = "Nu se poate accesa Azure Storage. Verifica autentificarea si permisiunile."
                }, statusCode: 503);
            }
        });

        api.MapGet("/{id:guid}/photo", async Task<IResult> (
            Guid id,
            HttpContext context,
            BlobContainerClient container,
            ILoggerFactory loggerFactory) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";

            await using var db = new SqliteConnection(connectionString);
            await db.OpenAsync(context.RequestAborted);

            await using var command = db.CreateCommand();

            command.CommandText = """
                SELECT PhotoBlobName FROM Announcements
                WHERE AnnouncementId = $id
                  AND PhotoBlobName IS NOT NULL
                  AND (
                      Status IN ('Active', 'Resolved')
                      OR $moderator = 1
                      OR AuthorId = $viewer
                  );
                """;

            command.Parameters.AddWithValue("$id", id.ToString());
            command.Parameters.AddWithValue(
                "$moderator",
                context.User.IsInRole("Moderator") ? 1 : 0);

            command.Parameters.AddWithValue("$viewer",
                (object?)context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? DBNull.Value);

            var name = await command.ExecuteScalarAsync(
                context.RequestAborted) as string;

            if (name is null)
                return Results.NotFound();

            try
            {
                var download = await container
                    .GetBlobClient(name)
                    .DownloadStreamingAsync(
                        cancellationToken: context.RequestAborted);

                return Results.Stream(
                    download.Value.Content,
                    name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                        ? "image/png"
                        : "image/jpeg");
            }
            catch (RequestFailedException ex) when (ex.Status == 404)
            {
                return Results.NotFound();
            }
            catch (Exception ex) when (
                ex is RequestFailedException or
                AuthenticationFailedException or
                CredentialUnavailableException)
            {
                loggerFactory.CreateLogger("Photos").LogWarning(
                    ex, "Citirea fotografiei din Azure a esuat.");

                return Results.StatusCode(503);
            }
        });
    }

    private static async Task CleanupAsync(
        BlobClient blob, ILogger logger)
    {
        try
        {
            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(10));

            await blob.DeleteIfExistsAsync(
                cancellationToken: timeout.Token);
        }
        catch (Exception ex) when (
            ex is RequestFailedException or
            OperationCanceledException or
            AuthenticationFailedException or
            CredentialUnavailableException)
        {
            logger.LogWarning(
                ex,
                "Nu s-a putut sterge fotografia neutilizata {BlobName}.",
                blob.Name);
        }
    }
}