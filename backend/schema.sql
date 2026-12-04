CREATE TABLE IF NOT EXISTS "Meetings" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Meetings" PRIMARY KEY AUTOINCREMENT,
    "UserId" INTEGER NOT NULL,
    "Title" TEXT NOT NULL,
    "MeetingDate" TEXT NOT NULL,
    "Transcript" TEXT NOT NULL,
    "Summary" TEXT NOT NULL,
    "DecisionsJson" TEXT NOT NULL,
    "AnalysisStatus" TEXT NOT NULL,
    "AnalysisError" TEXT NULL,
    "CreatedAt" TEXT NOT NULL
);
CREATE TABLE sqlite_sequence(name,seq);
CREATE TABLE IF NOT EXISTS "Users" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Users" PRIMARY KEY AUTOINCREMENT,
    "Email" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "PasswordHash" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "DeletedAt" TEXT NULL
);
CREATE TABLE IF NOT EXISTS "ActionItems" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_ActionItems" PRIMARY KEY AUTOINCREMENT,
    "MeetingId" INTEGER NOT NULL,
    "UserId" INTEGER NOT NULL,
    "Description" TEXT NOT NULL,
    "Owner" TEXT NULL,
    "DueDate" TEXT NULL,
    "Status" TEXT NOT NULL,
    "SourceQuote" TEXT NULL,
    CONSTRAINT "FK_ActionItems_Meetings_MeetingId" FOREIGN KEY ("MeetingId") REFERENCES "Meetings" ("Id") ON DELETE CASCADE
);
CREATE INDEX "IX_ActionItems_MeetingId" ON "ActionItems" ("MeetingId");
CREATE UNIQUE INDEX "IX_Users_Email" ON "Users" ("Email");
