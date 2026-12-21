using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Identity;
using System.Net.Mail;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using Azure.Identity;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

var databasePath = builder.Configuration["Database:Path"]
    ?? Path.Combine(
        builder.Environment.ContentRootPath,
        "App_Data",
        "lostfound.db");

var dataProtectionPath = builder.Configuration["DataProtection:Path"];

if (!string.IsNullOrWhiteSpace(dataProtectionPath))
{
    builder.Services.AddDataProtection()
        .SetApplicationName("LostAndFound")
        .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionPath));
}

var connectionString = new SqliteConnectionStringBuilder
{
  DataSource = databasePath,
  Mode = SqliteOpenMode.ReadWrite,
  ForeignKeys = true
}.ToString();

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "LostFound.Session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;

        options.ExpireTimeSpan = TimeSpan.FromHours(2);
        options.SlidingExpiration = false;

        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };

        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
});

builder.Services.AddRateLimiter(options =>
{
  options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

  options.AddFixedWindowLimiter("auth", limiter =>
  {
    limiter.PermitLimit = 10;
    limiter.Window = TimeSpan.FromMinutes(1);
    limiter.QueueLimit = 0;
  });
});

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 6 * 1024 * 1024;
});

Azure.Core.TokenCredential storageCredential =
    builder.Environment.IsDevelopment()
        ? new AzureCliCredential(new AzureCliCredentialOptions
        {
            ProcessTimeout = TimeSpan.FromSeconds(15)
        })
        : new ManagedIdentityCredential(
            ManagedIdentityId.SystemAssigned);

var blobOptions = new BlobClientOptions();
blobOptions.Retry.NetworkTimeout = TimeSpan.FromSeconds(20);
blobOptions.Retry.MaxRetries = 1;

builder.Services.AddSingleton(new BlobContainerClient(
    new Uri(builder.Configuration["Storage:ContainerUri"]
        ?? "https://stlf317562778.blob.core.windows.net/photos"),
    storageCredential,
    blobOptions));

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto;

    options.ForwardLimit = 1;
});

var notificationStore = new NotificationStore(connectionString);
await notificationStore.InitializeAsync();
builder.Services.AddSingleton(notificationStore);
var messagingMode = builder.Configuration["Notifications:Mode"]
    ?? (builder.Environment.IsDevelopment() ? "Local" : "ServiceBus");
if (messagingMode == "ServiceBus")
{
    var serviceBusNamespace = builder.Configuration["ServiceBus:FullyQualifiedNamespace"];
    if (string.IsNullOrWhiteSpace(serviceBusNamespace) ||
        !System.Text.RegularExpressions.Regex.IsMatch(serviceBusNamespace,
            @"^[a-zA-Z0-9-]+\.servicebus\.windows\.net$"))
        throw new InvalidOperationException("Configureaza ServiceBus:FullyQualifiedNamespace pentru notificari.");
    builder.Services.AddSingleton(_ => new ServiceBusClient(serviceBusNamespace, storageCredential,
        new ServiceBusClientOptions
        {
            TransportType = ServiceBusTransportType.AmqpWebSockets,
            RetryOptions = new ServiceBusRetryOptions
            {
                MaxRetries = 1, TryTimeout = TimeSpan.FromSeconds(20)
            }
        }));
    builder.Services.AddHostedService<NotificationConsumer>();
}
else if (messagingMode != "Local" || !builder.Environment.IsDevelopment())
    throw new InvalidOperationException("Notifications:Mode trebuie sa fie ServiceBus; Local este permis doar in Development.");
builder.Services.AddHostedService<NotificationPublisher>();

var app = builder.Build();

app.UseForwardedHeaders();

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Verificam tokenul pentru cererile care modifica date prin API.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api") &&
        !HttpMethods.IsGet(context.Request.Method) &&
        !HttpMethods.IsHead(context.Request.Method) &&
        !HttpMethods.IsOptions(context.Request.Method))
    {
        var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            context.Response.StatusCode = 400;
            await context.Response.WriteAsJsonAsync(new
            {
                error = "Verificarea de securitate a esuat. Reincarca pagina."
            });
            return;
        }
    }
    await next(context);
});

app.MapGet("/api/auth/csrf", (HttpContext context, IAntiforgery antiforgery) =>
{
    var tokens = antiforgery.GetAndStoreTokens(context);
    context.Response.Headers.CacheControl = "no-store";
    return Results.Ok(new { token = tokens.RequestToken });
});

app.UseDefaultFiles();
app.UseStaticFiles();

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

app.MapPost("/api/auth/register", async (RegisterRequest request) =>
{
  var name = request.DisplayName?.Trim() ?? "";
  var email = request.Email?.Trim().ToLowerInvariant() ?? "";
  var password = request.Password ?? "";

  if (name.Length is < 1 or > 100)
    return Results.BadRequest(new { error = "Numele este obligatoriu, maximum 100 de caractere." });

  if (email.Length > 254 ||
      !MailAddress.TryCreate(email, out var address) ||
      address.Address != email)
    return Results.BadRequest(new { error = "Adresa de email nu este valida." });

  if (password.Length is < 12 or > 128)
    return Results.BadRequest(new { error = "Parola trebuie sa aiba intre 12 si 128 de caractere." });

  var userId = Guid.NewGuid().ToString();
  var hasher = new PasswordHasher<string>();
  var passwordHash = hasher.HashPassword(userId, password);

  await using var connection = new SqliteConnection(connectionString);
  await connection.OpenAsync();
  using var transaction = connection.BeginTransaction();

  try
  {
    await using var userCommand = connection.CreateCommand();
    userCommand.Transaction = transaction;
    userCommand.CommandText = """
            INSERT INTO Users (UserId, DisplayName, Email, Role)
            VALUES ($id, $name, $email, 'Student');
            """;

    userCommand.Parameters.AddWithValue("$id", userId);
    userCommand.Parameters.AddWithValue("$name", name);
    userCommand.Parameters.AddWithValue("$email", email);
    await userCommand.ExecuteNonQueryAsync();

    await using var credentialsCommand = connection.CreateCommand();
    credentialsCommand.Transaction = transaction;
    credentialsCommand.CommandText = """
            INSERT INTO UserCredentials (UserId, PasswordHash)
            VALUES ($id, $hash);
            """;

    credentialsCommand.Parameters.AddWithValue("$id", userId);
    credentialsCommand.Parameters.AddWithValue("$hash", passwordHash);
    await credentialsCommand.ExecuteNonQueryAsync();

    transaction.Commit();

    return Results.Json(
        new { userId, displayName = name, email, role = "Student" },
        statusCode: StatusCodes.Status201Created);
  }
  catch (SqliteException ex) when (
      ex.SqliteExtendedErrorCode is 2067 or 1555)
  {
    transaction.Rollback();

    return Results.Conflict(new
    {
      error = "Contul nu poate fi creat cu aceste date."
    });
  }
}).RequireRateLimiting("auth");

app.MapPost("/api/auth/login",
    async (LoginRequest request, HttpContext context) =>
{
    var email = request.Email?.Trim().ToLowerInvariant() ?? "";
    var password = request.Password ?? "";

    if (email.Length is < 1 or > 254 ||
        password.Length is < 1 or > 128)
        return Results.Unauthorized();

    await using var connection = new SqliteConnection(connectionString);
    await connection.OpenAsync();

    await using var command = connection.CreateCommand();
    command.CommandText = """
        SELECT u.UserId, u.DisplayName, u.Role, c.PasswordHash
        FROM Users u
        JOIN UserCredentials c ON c.UserId = u.UserId
        WHERE lower(trim(u.Email)) = $email;
        """;
    command.Parameters.AddWithValue("$email", email);

    string userId;
    string displayName;
    string role;
    string passwordHash;

    await using (var reader = await command.ExecuteReaderAsync())
    {
        if (!await reader.ReadAsync())
            return Results.Unauthorized();

        userId = reader.GetString(0);
        displayName = reader.GetString(1);
        role = reader.GetString(2);
        passwordHash = reader.GetString(3);
    }

    var hasher = new PasswordHasher<string>();
    var verification = hasher.VerifyHashedPassword(
        userId, passwordHash, password);

    if (verification == PasswordVerificationResult.Failed)
        return Results.Unauthorized();

    if (verification == PasswordVerificationResult.SuccessRehashNeeded)
    {
        await using var update = connection.CreateCommand();
        update.CommandText = """
            UPDATE UserCredentials
            SET PasswordHash = $hash
            WHERE UserId = $id;
            """;
        update.Parameters.AddWithValue(
            "$hash", hasher.HashPassword(userId, password));
        update.Parameters.AddWithValue("$id", userId);
        await update.ExecuteNonQueryAsync();
    }

    var claims = new[]
    {
        new Claim(ClaimTypes.NameIdentifier, userId),
        new Claim(ClaimTypes.Name, displayName),
        new Claim(ClaimTypes.Role, role)
    };

    var identity = new ClaimsIdentity(
        claims, CookieAuthenticationDefaults.AuthenticationScheme);

    await context.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(identity),
        new AuthenticationProperties { IsPersistent = false });

    return Results.Ok(new { userId, displayName, role });
}).RequireRateLimiting("auth");

app.MapGet("/api/auth/me", (HttpContext context) =>
{
    return Results.Ok(new
    {
        userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier),
        displayName = context.User.Identity?.Name,
        role = context.User.FindFirstValue(ClaimTypes.Role)
    });
}).RequireAuthorization();

app.MapPost("/api/auth/logout", async (HttpContext context) =>
{
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Ok(new { message = "Te-ai deconectat." });
}).RequireAuthorization();

app.MapAnnouncementEndpoints(connectionString);
app.MapAnnouncementEditEndpoints(connectionString);
app.MapClaimEndpoints(connectionString);
app.MapClaimDecisionEndpoints(connectionString);
app.MapAnnouncementResolveEndpoints(connectionString);
app.MapNotificationEndpoints(connectionString);
app.MapFollowedLocationEndpoints(connectionString);
app.MapModerationEndpoints(connectionString);
app.MapPhotoEndpoints(connectionString);

app.Run();

record RegisterRequest(
    string? DisplayName,
    string? Email,
    string? Password);

record LoginRequest(string? Email, string? Password);