using Azure.Messaging.ServiceBus;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

var folder = Path.Combine(Path.GetTempPath(), "lostfound-notifications-" + Guid.NewGuid());
Directory.CreateDirectory(folder);
try
{
    var connection = new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(folder, "test.db"), ForeignKeys = true
    }.ToString();
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
    await using var db = new SqliteConnection(connection);
    await db.OpenAsync();
    async Task Execute(string sql)
    {
        await using var cmd = db.CreateCommand(); cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }
    async Task<long> Count(string sql)
    {
        await using var cmd = db.CreateCommand(); cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }
    void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
    }
    foreach (var file in new[] { "01-schema.sql", "02-seed.sql", "03-auth.sql" })
        await Execute(await File.ReadAllTextAsync(Path.Combine(root, "sql/sqlite", file)));
    const string user = "00000000-0000-0000-0000-000000000001";
    const string ann = "00000000-0000-0000-0000-000000000002";
    await Execute($"""
        INSERT INTO Users(UserId, DisplayName, Email) VALUES ('{user}', 'Test', 'test@example.test');
        INSERT INTO Announcements(AnnouncementId,AuthorId,CategoryId,LocationId,Title,Description,Type,EventDate)
        VALUES ('{ann}','{user}',1,1,'Test','Test','Found','2026-12-21');
        INSERT INTO Notifications(NotificationId,RecipientId,AnnouncementId,Message)
        VALUES ('legacy','{user}','{ann}','Notificare existenta');
        """);
    var store = new NotificationStore(connection);
    await store.InitializeAsync(); await store.InitializeAsync();
    Check(await Count("SELECT count(*) FROM Notifications WHERE NotificationId='legacy'") == 1,
        "Migratia trebuie sa pastreze notificarile vechi.");
    var id = Guid.NewGuid();
    await Execute($"""
        BEGIN;
        INSERT INTO NotificationOutbox(NotificationId,RecipientId,AnnouncementId,Message)
        VALUES ('{id}','{user}','{ann}','Notificare noua');
        ROLLBACK;
        """);
    Check((await store.PendingAsync(default)).Count == 0, "Rollback-ul nu trebuie sa lase mesaje de trimis.");
    await Execute($"INSERT INTO NotificationOutbox(NotificationId,RecipientId,AnnouncementId,Message) VALUES ('{id}','{user}','{ann}','Notificare noua');");
    Check(await Count($"SELECT count(*) FROM Notifications WHERE NotificationId='{id}'") == 0,
        "Scrierea outbox-ului nu trebuie sa creeze imediat notificarea.");
    // Simuleaza Send acceptat de broker, cu confirmarea pierduta inainte de MarkSent.
    var attempts = new List<ServiceBusMessage>();
    var firstAttempt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var transport = new FakeClient(attempts, firstAttempt);
    var config = new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["ServiceBus:QueueName"] = "notifications" }).Build();
    using (var publisher = new NotificationPublisher(store, NullLogger<NotificationPublisher>.Instance, transport, config))
    {
        await publisher.StartAsync(default);
        await firstAttempt.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await publisher.StopAsync(default);
    }
    Check((await store.PendingAsync(default)).Contains(id), "Un send neconfirmat trebuie sa ramana pending.");
    using (var publisher = new NotificationPublisher(store, NullLogger<NotificationPublisher>.Instance, transport, config))
    {
        await publisher.StartAsync(default);
        for (var n = 0; n < 100 && (await store.PendingAsync(default)).Contains(id); n++)
            await Task.Delay(50);
        await publisher.StopAsync(default);
    }
    Check(!(await store.PendingAsync(default)).Contains(id), "Send-ul confirmat trebuie marcat trimis.");
    Check(attempts.Count == 2 && attempts.All(m => m.MessageId == id.ToString()), "Retry-ul trebuie sa pastreze MessageId.");
    Check(attempts.All(m => NotificationContract.Read(m.Body.ToString())?.NotificationId == id), "Contractul trebuie sa pastreze ID-ul.");
    Check(await store.ApplyAsync(id, default), "Prima procesare trebuie sa creeze notificarea.");
    await Execute($"UPDATE Notifications SET IsRead=1 WHERE NotificationId='{id}';");
    var copies = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => store.ApplyAsync(id, default))));
    Check(copies.All(applied => !applied), "Copiile nu trebuie sa repete efectul.");
    Check(await Count($"SELECT count(*) FROM Notifications WHERE NotificationId='{id}' AND IsRead=1") == 1,
        "Redelivrarea nu trebuie sa dubleze notificarea sau sa o marcheze necitita.");
    // Daca scrierea ProcessedOperations esueaza, inserarea notificarii trebuie anulata.
    var broken = Guid.NewGuid();
    await Execute($"""
        INSERT INTO NotificationOutbox(NotificationId,RecipientId,AnnouncementId,Message)
        VALUES ('{broken}','{user}','{ann}','Atomicitate');
        CREATE TRIGGER fail_processing BEFORE INSERT ON ProcessedOperations
        WHEN NEW.OperationId='notification:{broken}' BEGIN SELECT RAISE(ABORT,'test failure'); END;
        """);
    try { await store.ApplyAsync(broken, default); throw new Exception("Era asteptata o eroare SQLite."); }
    catch (SqliteException) { }
    Check(await Count($"SELECT count(*) FROM Notifications WHERE NotificationId='{broken}'") == 0, "Procesarea partiala trebuie anulata.");
    await Execute("DROP TRIGGER fail_processing;");
    Check(await store.ApplyAsync(broken, default), "Retry dupa remediere trebuie sa reuseasca.");
    try { await store.ApplyAsync(Guid.NewGuid(), default); throw new Exception("ID necunoscut acceptat."); }
    catch (UnknownNotificationException) { }
    foreach (var invalid in new[] { "null", "{}", "invalid", $"{{\"schemaVersion\":99,\"notificationId\":\"{id}\"}}", $"{{\"schemaVersion\":1,\"notificationId\":\"{id}\",\"sasUrl\":\"secret\"}}" })
        Check(NotificationContract.Read(invalid) is null, "Contract invalid acceptat.");
    Console.WriteLine("OK: migratie, rollback outbox, send neconfirmat + retry, MessageId stabil, duplicate, atomicitate si contract JSON.");
}
finally
{
    SqliteConnection.ClearAllPools();
    Directory.Delete(folder, recursive: true);
}

sealed class FakeClient(List<ServiceBusMessage> attempts, TaskCompletionSource firstAttempt) : ServiceBusClient
{
    public override ServiceBusSender CreateSender(string queueName) => new FakeSender(attempts, firstAttempt);
}
sealed class FakeSender(List<ServiceBusMessage> attempts, TaskCompletionSource firstAttempt) : ServiceBusSender
{
    public override Task SendMessageAsync(ServiceBusMessage message, CancellationToken cancellationToken = default)
    {
        attempts.Add(message);
        if (attempts.Count == 1)
        {
            firstAttempt.TrySetResult();
            throw new TimeoutException("Simulare: brokerul a primit mesajul, confirmarea s-a pierdut.");
        }
        return Task.CompletedTask;
    }
}
