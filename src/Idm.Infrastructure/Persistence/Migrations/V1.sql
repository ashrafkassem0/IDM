-- V1 schema. Lists and settings values are JSON text.
-- LoginSecretRefId and Downloads.SecretRefId are vault identifiers. The password is not stored.

CREATE TABLE IF NOT EXISTS Downloads (
    Id TEXT NOT NULL PRIMARY KEY,
    State TEXT NOT NULL,
    Url TEXT NOT NULL,
    TempPath TEXT NOT NULL,
    FinalPath TEXT NOT NULL,
    TotalBytes INTEGER NOT NULL,
    ReceivedBytes INTEGER NOT NULL,
    QueueId TEXT NULL,
    Attempts INTEGER NOT NULL,
    Protocol TEXT NOT NULL,
    ETag TEXT NULL,
    LastModified TEXT NULL,
    CategoryId TEXT NULL,
    SecretRefId TEXT NULL,
    ScanResult TEXT NULL
);

CREATE TABLE IF NOT EXISTS Segments (
    DownloadId TEXT NOT NULL,
    Start INTEGER NOT NULL,
    End INTEGER NOT NULL,
    Received INTEGER NOT NULL,
    State TEXT NOT NULL,
    Owner TEXT NULL,
    PRIMARY KEY (DownloadId, Start),
    CHECK (End >= Start),
    FOREIGN KEY (DownloadId) REFERENCES Downloads (Id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS Queues (
    Id TEXT NOT NULL PRIMARY KEY,
    Name TEXT NOT NULL,
    Kind TEXT NOT NULL,
    Mode TEXT NOT NULL,
    StartAt TEXT NULL,
    StopAt TEXT NULL,
    EveryMinutes INTEGER NULL,
    ParallelFiles INTEGER NOT NULL,
    MaxAttempts INTEGER NULL,
    OnComplete TEXT NOT NULL,
    ForceTerminate INTEGER NOT NULL,
    CHECK (ForceTerminate IN (0, 1))
);

CREATE TABLE IF NOT EXISTS QueueItems (
    QueueId TEXT NOT NULL,
    DownloadId TEXT NOT NULL,
    Position INTEGER NOT NULL,
    PRIMARY KEY (QueueId, DownloadId),
    FOREIGN KEY (QueueId) REFERENCES Queues (Id) ON DELETE CASCADE,
    FOREIGN KEY (DownloadId) REFERENCES Downloads (Id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS Categories (
    Id TEXT NOT NULL PRIMARY KEY,
    Name TEXT NOT NULL,
    Extensions TEXT NOT NULL,
    SiteMask TEXT NULL,
    Folder TEXT NOT NULL,
    RememberLastFolder INTEGER NOT NULL,
    CHECK (RememberLastFolder IN (0, 1))
);

CREATE TABLE IF NOT EXISTS Settings (
    "Key" TEXT NOT NULL PRIMARY KEY,
    "Value" TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS GrabberProjects (
    Id TEXT NOT NULL PRIMARY KEY,
    Name TEXT NOT NULL,
    Description TEXT NOT NULL,
    StartPage TEXT NOT NULL,
    LoginUserName TEXT NULL,
    LoginSecretRefId TEXT NULL,
    ExitPages TEXT NOT NULL,
    Template TEXT NULL,
    SaveMode TEXT NOT NULL,
    ConvertLinks INTEGER NOT NULL,
    OverwriteExisting INTEGER NOT NULL,
    PageFilters TEXT NOT NULL,
    FileFilters TEXT NOT NULL,
    MinimumFileBytes INTEGER NULL,
    MaximumFileBytes INTEGER NULL,
    ResultsJson TEXT NOT NULL DEFAULT '[]',
    CurrentSiteDepth INTEGER NOT NULL,
    OtherSitesDepth INTEGER NOT NULL,
    ExploreJavaScript INTEGER NOT NULL DEFAULT 0,
    StartAt TEXT NULL,
    StopAt TEXT NULL,
    RunState TEXT NOT NULL,
    CHECK (ConvertLinks IN (0, 1)),
    CHECK (OverwriteExisting IN (0, 1)),
    CHECK (ExploreJavaScript IN (0, 1)),
    CHECK (LoginSecretRefId IS NULL OR LoginUserName IS NOT NULL)
);

CREATE TABLE IF NOT EXISTS SchemaVersion (
    Version INTEGER NOT NULL
);
