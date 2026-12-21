PRAGMA foreign_keys = ON;

BEGIN;

CREATE TABLE UserCredentials (
    UserId TEXT NOT NULL PRIMARY KEY,
    PasswordHash TEXT NOT NULL
        CHECK (length(PasswordHash) > 0),
    FOREIGN KEY (UserId) REFERENCES Users(UserId)
);

CREATE UNIQUE INDEX UX_Users_NormalizedEmail
ON Users(lower(trim(Email)));

COMMIT;