CREATE TABLE dbo.Users (
    UserId       UNIQUEIDENTIFIER NOT NULL
                CONSTRAINT PK_Users PRIMARY KEY,
    DisplayName  NVARCHAR(100) NOT NULL,
    Email        NVARCHAR(254) NOT NULL
                CONSTRAINT UQ_Users_Email UNIQUE,
    Role         VARCHAR(20) NOT NULL
                CONSTRAINT DF_Users_Role DEFAULT 'Student',
    CreatedAtUtc DATETIME2 NOT NULL
                CONSTRAINT DF_Users_Created DEFAULT SYSUTCDATETIME(),

    CONSTRAINT CK_Users_Role
        CHECK (Role IN ('Student', 'Moderator'))
);
GO

CREATE TABLE dbo.Categories (
    CategoryId INT NOT NULL
              CONSTRAINT PK_Categories PRIMARY KEY,
    Name       NVARCHAR(100) NOT NULL
              CONSTRAINT UQ_Categories_Name UNIQUE
);
GO

CREATE TABLE dbo.Locations (
    LocationId INT NOT NULL
              CONSTRAINT PK_Locations PRIMARY KEY,
    Name       NVARCHAR(100) NOT NULL
              CONSTRAINT UQ_Locations_Name UNIQUE
);
GO

CREATE TABLE dbo.Announcements (
    AnnouncementId UNIQUEIDENTIFIER NOT NULL
                  CONSTRAINT PK_Announcements PRIMARY KEY,
    AuthorId       UNIQUEIDENTIFIER NOT NULL,
    CategoryId     INT NOT NULL,
    LocationId     INT NOT NULL,
    Title          NVARCHAR(150) NOT NULL,
    Description    NVARCHAR(2000) NOT NULL,
    Type           VARCHAR(10) NOT NULL,
    EventDate      DATE NOT NULL,
    PhotoBlobName  NVARCHAR(400) NULL,
    Status         VARCHAR(10) NOT NULL
                  CONSTRAINT DF_Announcements_Status DEFAULT 'Active',
    HiddenReason   NVARCHAR(500) NULL,
    CreatedAtUtc   DATETIME2 NOT NULL
                  CONSTRAINT DF_Announcements_Created
                  DEFAULT SYSUTCDATETIME(),

    CONSTRAINT FK_Announcements_Users
        FOREIGN KEY (AuthorId)
        REFERENCES dbo.Users(UserId),

    CONSTRAINT FK_Announcements_Categories
        FOREIGN KEY (CategoryId)
        REFERENCES dbo.Categories(CategoryId),

    CONSTRAINT FK_Announcements_Locations
        FOREIGN KEY (LocationId)
        REFERENCES dbo.Locations(LocationId),

    CONSTRAINT CK_Announcements_Type
        CHECK (Type IN ('Lost', 'Found')),

    CONSTRAINT CK_Announcements_Status
        CHECK (Status IN ('Active', 'Resolved', 'Hidden')),

    CONSTRAINT CK_Announcements_Title
        CHECK (LEN(LTRIM(RTRIM(Title))) > 0),

    CONSTRAINT CK_Announcements_Description
        CHECK (LEN(LTRIM(RTRIM(Description))) > 0),

    CONSTRAINT CK_Announcements_HiddenReason
        CHECK (
            Status <> 'Hidden'
            OR (
                HiddenReason IS NOT NULL
                AND LEN(LTRIM(RTRIM(HiddenReason))) > 0
            )
        )
);
GO

CREATE TABLE dbo.Claims (
    ClaimId        UNIQUEIDENTIFIER NOT NULL
                  CONSTRAINT PK_Claims PRIMARY KEY,
    AnnouncementId UNIQUEIDENTIFIER NOT NULL,
    ApplicantId    UNIQUEIDENTIFIER NOT NULL,
    Details        NVARCHAR(2000) NOT NULL,
    Status         VARCHAR(10) NOT NULL
                  CONSTRAINT DF_Claims_Status DEFAULT 'Pending',
    CreatedAtUtc   DATETIME2 NOT NULL
                  CONSTRAINT DF_Claims_Created DEFAULT SYSUTCDATETIME(),

    CONSTRAINT FK_Claims_Announcements
        FOREIGN KEY (AnnouncementId)
        REFERENCES dbo.Announcements(AnnouncementId),

    CONSTRAINT FK_Claims_Users
        FOREIGN KEY (ApplicantId)
        REFERENCES dbo.Users(UserId),

    CONSTRAINT UQ_Claims_Announcement_Applicant
        UNIQUE (AnnouncementId, ApplicantId),

    CONSTRAINT CK_Claims_Status
        CHECK (Status IN ('Pending', 'Accepted', 'Rejected', 'Closed')),

    CONSTRAINT CK_Claims_Details
        CHECK (LEN(LTRIM(RTRIM(Details))) > 0)
);
GO

CREATE TABLE dbo.FollowedLocations (
    UserId     UNIQUEIDENTIFIER NOT NULL,
    LocationId INT NOT NULL,

    CONSTRAINT PK_FollowedLocations
        PRIMARY KEY (UserId, LocationId),

    CONSTRAINT FK_FollowedLocations_Users
        FOREIGN KEY (UserId)
        REFERENCES dbo.Users(UserId),

    CONSTRAINT FK_FollowedLocations_Locations
        FOREIGN KEY (LocationId)
        REFERENCES dbo.Locations(LocationId)
);
GO

CREATE TABLE dbo.Notifications (
    NotificationId UNIQUEIDENTIFIER NOT NULL
                  CONSTRAINT PK_Notifications PRIMARY KEY,
    RecipientId    UNIQUEIDENTIFIER NOT NULL,
    AnnouncementId UNIQUEIDENTIFIER NOT NULL,
    Message        NVARCHAR(500) NOT NULL,
    IsRead         BIT NOT NULL
                  CONSTRAINT DF_Notifications_IsRead DEFAULT 0,
    CreatedAtUtc   DATETIME2 NOT NULL
                  CONSTRAINT DF_Notifications_Created
                  DEFAULT SYSUTCDATETIME(),

    CONSTRAINT FK_Notifications_Users
        FOREIGN KEY (RecipientId)
        REFERENCES dbo.Users(UserId),

    CONSTRAINT FK_Notifications_Announcements
        FOREIGN KEY (AnnouncementId)
        REFERENCES dbo.Announcements(AnnouncementId)
);
GO

CREATE TABLE dbo.ProcessedOperations (
    OperationId    UNIQUEIDENTIFIER NOT NULL
                  CONSTRAINT PK_ProcessedOperations PRIMARY KEY,
    ProcessedAtUtc DATETIME2 NOT NULL
                  CONSTRAINT DF_ProcessedOperations_Date
                  DEFAULT SYSUTCDATETIME()
);
GO