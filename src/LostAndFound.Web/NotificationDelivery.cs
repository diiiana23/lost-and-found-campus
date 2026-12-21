using System.Text.Json;
using System.Text.Json.Serialization;
using Azure.Messaging.ServiceBus;
using Microsoft.Data.Sqlite;

// Contractul trimis prin Azure contine numai versiunea si identificatorul operatiei.
public record NotificationJob(int SchemaVersion, Guid NotificationId);

public static class NotificationContract
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static NotificationJob? Read(string body)
    {
        try
        {
            var job = JsonSerializer.Deserialize<NotificationJob>(body, Json);
            return job is { SchemaVersion: 1 } && job.NotificationId != Guid.Empty ? job : null;
        }
        catch (JsonException) { return null; }
    }
}

public class UnknownNotificationException() : Exception("Notificarea nu exista in outbox.");

public sealed class NotificationStore(string connectionString)
{
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        var sql = await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "notification-outbox.sql"), ct);
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<List<Guid>> PendingAsync(CancellationToken ct)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT NotificationId FROM NotificationOutbox
            WHERE SentAtUtc IS NULL ORDER BY CreatedAtUtc, NotificationId LIMIT 50;
            """;
        await using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<Guid>();
        while (await reader.ReadAsync(ct)) result.Add(Guid.Parse(reader.GetString(0)));
        return result;
    }

    public async Task MarkSentAsync(Guid id, CancellationToken ct)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandText = """
            UPDATE NotificationOutbox SET SentAtUtc = strftime('%Y-%m-%dT%H:%M:%fZ','now')
            WHERE NotificationId = $id AND SentAtUtc IS NULL;
            """;
        command.Parameters.AddWithValue("$id", id.ToString());
        await command.ExecuteNonQueryAsync(ct);
    }

    // Notificarea si inregistrarea procesarii se confirma in aceeasi tranzactie SQLite.
    // Un crash dupa commit, inainte de Complete, poate redelivra mesajul fara a dubla efectul.
    public async Task<bool> ApplyAsync(Guid id, CancellationToken ct)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(ct);
        using var tx = db.BeginTransaction();
        await using var command = db.CreateCommand();
        command.Transaction = tx;
        command.Parameters.AddWithValue("$id", id.ToString());
        command.Parameters.AddWithValue("$operation", "notification:" + id);
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM ProcessedOperations WHERE OperationId = $operation);";
        if (Convert.ToInt64(await command.ExecuteScalarAsync(ct)) == 1) return false;

        command.CommandText = "SELECT EXISTS(SELECT 1 FROM NotificationOutbox WHERE NotificationId = $id);";
        if (Convert.ToInt64(await command.ExecuteScalarAsync(ct)) != 1)
            throw new UnknownNotificationException();

        command.CommandText = """
            INSERT INTO Notifications(NotificationId, RecipientId, AnnouncementId, Message, CreatedAtUtc)
            SELECT NotificationId, RecipientId, AnnouncementId, Message, CreatedAtUtc
            FROM NotificationOutbox WHERE NotificationId = $id
            ON CONFLICT(NotificationId) DO NOTHING;
            """;
        var inserted = await command.ExecuteNonQueryAsync(ct) == 1;
        command.CommandText = "INSERT INTO ProcessedOperations(OperationId) VALUES ($operation);";
        await command.ExecuteNonQueryAsync(ct);
        tx.Commit();
        return inserted;
    }
}

public sealed class NotificationPublisher(
    NotificationStore store, ILogger<NotificationPublisher> log,
    ServiceBusClient? client = null, IConfiguration? config = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // In Development, fara namespace configurat: procesare locala explicita, fara Azure.
        await using var sender = client?.CreateSender(config!["ServiceBus:QueueName"] ?? "notifications");
        log.LogInformation("Notificari: mod {Mode}", sender is null ? "Local (fara Service Bus)" : "ServiceBus");
        while (!ct.IsCancellationRequested)
        {
            try
            {
                foreach (var id in await store.PendingAsync(ct))
                {
                    if (sender is null)
                        await store.ApplyAsync(id, ct);
                    else
                    {
                        var message = new ServiceBusMessage(BinaryData.FromObjectAsJson(
                            new NotificationJob(1, id), NotificationContract.Json))
                        {
                            MessageId = id.ToString(), ContentType = "application/json",
                            Subject = "notification.requested.v1"
                        };
                        await sender.SendMessageAsync(message, ct);
                    }
                    // Marcam trimis numai dupa confirmarea brokerului (sau dupa aplicarea locala).
                    await store.MarkSentAsync(id, ct);
                    log.LogInformation("Notification {NotificationId}: {Action}", id,
                        sender is null ? "aplicata local" : "trimisa in Service Bus");
                }
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Trimiterea notificarilor nu a reusit; outbox-ul se reincearca in 15 secunde.");
                await Task.Delay(TimeSpan.FromSeconds(15), ct);
            }
        }
    }
}

public sealed class NotificationConsumer(
    NotificationStore store, ServiceBusClient client,
    IConfiguration config, ILogger<NotificationConsumer> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await using var receiver = client.CreateReceiver(config["ServiceBus:QueueName"] ?? "notifications",
            new ServiceBusReceiverOptions { ReceiveMode = ServiceBusReceiveMode.PeekLock });
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var message = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(10), ct);
                if (message is null) continue;
                var job = message.ContentType == "application/json"
                    ? NotificationContract.Read(message.Body.ToString()) : null;
                if (job is null || message.MessageId != job.NotificationId.ToString())
                {
                    await receiver.DeadLetterMessageAsync(message, "InvalidNotificationContract",
                        "Sunt acceptate numai schemaVersion=1 si notificationId GUID, cu MessageId identic.", ct);
                    log.LogWarning("Mesaj invalid mutat in dead-letter queue.");
                    continue;
                }
                try
                {
                    var applied = await store.ApplyAsync(job.NotificationId, ct);
                    await receiver.CompleteMessageAsync(message, ct);
                    log.LogInformation("Notification {NotificationId}: {Result}; delivery {DeliveryCount}",
                        job.NotificationId, applied ? "procesata" : "duplicat ignorat", message.DeliveryCount);
                }
                catch (UnknownNotificationException)
                {
                    await receiver.DeadLetterMessageAsync(message, "UnknownNotification",
                        "Identificatorul nu exista in baza acestei aplicatii. Verifica mediul sau backupul.", ct);
                    log.LogWarning("Notification {NotificationId}: lipseste din outbox; dead-letter.", job.NotificationId);
                }
                catch (SqliteException ex)
                {
                    log.LogWarning(ex, "Notification {NotificationId}: eroare SQLite; reincercare limitata de MaxDeliveryCount.", job.NotificationId);
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                    await receiver.AbandonMessageAsync(message, cancellationToken: ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                // Daca Complete nu reuseste, lock-ul expira si mesajul este redelivrat.
                log.LogWarning(ex, "Consumatorul Service Bus reincearca in 15 secunde.");
                await Task.Delay(TimeSpan.FromSeconds(15), ct);
            }
        }
    }
}
