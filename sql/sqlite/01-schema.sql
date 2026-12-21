-- SQLite: GUID si date UTC stocate ca TEXT. Activati FK la fiecare conexiune.
PRAGMA foreign_keys = ON;
BEGIN;

CREATE TABLE Users (
    UserId       TEXT NOT NULL
                CONSTRAINT PK_Users PRIMARY KEY,
    DisplayName  TEXT NOT NULL,
    Email        TEXT NOT NULL
                CONSTRAINT UQ_Users_Email UNIQUE,
    Role         TEXT NOT NULL
                CONSTRAINT DF_Users_Role DEFAULT 'Student',
    CreatedAtUtc TEXT NOT NULL
                CONSTRAINT DF_Users_Created DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

    CONSTRAINT CK_Users_Role
        CHECK (Role IN ('Student', 'Moderator'))
);

CREATE TABLE Categories (
    CategoryId INTEGER NOT NULL
              CONSTRAINT PK_Categories PRIMARY KEY,
    Name       TEXT NOT NULL
              CONSTRAINT UQ_Categories_Name UNIQUE
);

CREATE TABLE Locations (
    LocationId INTEGER NOT NULL
              CONSTRAINT PK_Locations PRIMARY KEY,
    Name       TEXT NOT NULL
              CONSTRAINT UQ_Locations_Name UNIQUE
);

CREATE TABLE Announcements (
    AnnouncementId TEXT NOT NULL
                  CONSTRAINT PK_Announcements PRIMARY KEY,
    AuthorId       TEXT NOT NULL,
    CategoryId     INTEGER NOT NULL,
    LocationId     INTEGER NOT NULL,
    Title          TEXT NOT NULL,
    Description    TEXT NOT NULL,
    Type           TEXT NOT NULL,
    EventDate      TEXT NOT NULL,
    PhotoBlobName  TEXT NULL,
    Status         TEXT NOT NULL
                  CONSTRAINT DF_Announcements_Status DEFAULT 'Active',
    HiddenReason   TEXT NULL,
    CreatedAtUtc   TEXT NOT NULL
                  CONSTRAINT DF_Announcements_Created
                  DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

    CONSTRAINT FK_Announcements_Users
        FOREIGN KEY (AuthorId)
        REFERENCES Users(UserId),

    CONSTRAINT FK_Announcements_Categories
        FOREIGN KEY (CategoryId)
        REFERENCES Categories(CategoryId),

    CONSTRAINT FK_Announcements_Locations
        FOREIGN KEY (LocationId)
        REFERENCES Locations(LocationId),

    CONSTRAINT CK_Announcements_Type
        CHECK (Type IN ('Lost', 'Found')),

    CONSTRAINT CK_Announcements_Status
        CHECK (Status IN ('Active', 'Resolved', 'Hidden')),

    CONSTRAINT CK_Announcements_Title
        CHECK (length(LTRIM(RTRIM(Title))) > 0),

    CONSTRAINT CK_Announcements_Description
        CHECK (length(LTRIM(RTRIM(Description))) > 0),

    CONSTRAINT CK_Announcements_HiddenReason
        CHECK (
            Status <> 'Hidden'
            OR (
                HiddenReason IS NOT NULL
                AND length(LTRIM(RTRIM(HiddenReason))) > 0
            )
        )
);

CREATE TABLE Claims (
    ClaimId        TEXT NOT NULL
                  CONSTRAINT PK_Claims PRIMARY KEY,
    AnnouncementId TEXT NOT NULL,
    ApplicantId    TEXT NOT NULL,
    Details        TEXT NOT NULL,
    Status         TEXT NOT NULL
                  CONSTRAINT DF_Claims_Status DEFAULT 'Pending',
    CreatedAtUtc   TEXT NOT NULL
                  CONSTRAINT DF_Claims_Created DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

    CONSTRAINT FK_Claims_Announcements
        FOREIGN KEY (AnnouncementId)
        REFERENCES Announcements(AnnouncementId),

    CONSTRAINT FK_Claims_Users
        FOREIGN KEY (ApplicantId)
        REFERENCES Users(UserId),

    CONSTRAINT UQ_Claims_Announcement_Applicant
        UNIQUE (AnnouncementId, ApplicantId),

    CONSTRAINT CK_Claims_Status
        CHECK (Status IN ('Pending', 'Accepted', 'Rejected', 'Closed')),

    CONSTRAINT CK_Claims_Details
        CHECK (length(LTRIM(RTRIM(Details))) > 0)
);

CREATE TABLE FollowedLocations (
    UserId     TEXT NOT NULL,
    LocationId INTEGER NOT NULL,

    CONSTRAINT PK_FollowedLocations
        PRIMARY KEY (UserId, LocationId),

    CONSTRAINT FK_FollowedLocations_Users
        FOREIGN KEY (UserId)
        REFERENCES Users(UserId),

    CONSTRAINT FK_FollowedLocations_Locations
        FOREIGN KEY (LocationId)
        REFERENCES Locations(LocationId)
);

CREATE TABLE Notifications (
    NotificationId TEXT NOT NULL
                  CONSTRAINT PK_Notifications PRIMARY KEY,
    RecipientId    TEXT NOT NULL,
    AnnouncementId TEXT NOT NULL,
    Message        TEXT NOT NULL,
    IsRead         INTEGER NOT NULL
                  CONSTRAINT DF_Notifications_IsRead DEFAULT 0,
    CreatedAtUtc   TEXT NOT NULL
                  CONSTRAINT DF_Notifications_Created
                  DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ', 'now')),

    CONSTRAINT FK_Notifications_Users
        FOREIGN KEY (RecipientId)
        REFERENCES Users(UserId),

    CONSTRAINT FK_Notifications_Announcements
        FOREIGN KEY (AnnouncementId)
        REFERENCES Announcements(AnnouncementId)
);

CREATE TABLE ProcessedOperations (
    OperationId    TEXT NOT NULL
                  CONSTRAINT PK_ProcessedOperations PRIMARY KEY,
    ProcessedAtUtc TEXT NOT NULL
                  CONSTRAINT DF_ProcessedOperations_Date
                  DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ', 'now'))
);

CREATE UNIQUE INDEX UX_Claims_OneAccepted
ON Claims(AnnouncementId) WHERE Status = 'Accepted';

COMMIT;
