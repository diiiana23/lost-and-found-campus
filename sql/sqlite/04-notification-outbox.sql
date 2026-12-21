-- Migratie aditiva si repetabila. Nu modifica notificarile existente.
PRAGMA foreign_keys = ON;
BEGIN;
CREATE TABLE IF NOT EXISTS NotificationOutbox (
    NotificationId TEXT NOT NULL PRIMARY KEY,
    RecipientId TEXT NOT NULL REFERENCES Users(UserId),
    AnnouncementId TEXT NOT NULL REFERENCES Announcements(AnnouncementId),
    Message TEXT NOT NULL,
    CreatedAtUtc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),
    SentAtUtc TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_NotificationOutbox_Pending
ON NotificationOutbox(CreatedAtUtc, NotificationId) WHERE SentAtUtc IS NULL;
COMMIT;
