USE [BancoSangreDb];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF COL_LENGTH(N'req.HemovigilanceReport', N'PayloadHash') IS NULL
    ALTER TABLE req.HemovigilanceReport ADD PayloadHash binary(32) NULL;

IF OBJECT_ID(N'req.HemovigilanceFollowUp', N'U') IS NULL
BEGIN
    CREATE TABLE req.HemovigilanceFollowUp
    (
        FollowUpId bigint IDENTITY NOT NULL CONSTRAINT PK_HemovigilanceFollowUp PRIMARY KEY,
        FollowUpUid uniqueidentifier NOT NULL CONSTRAINT DF_HemovigilanceFollowUp_Uid DEFAULT NEWSEQUENTIALID(),
        HemovigilanceReportId bigint NOT NULL,
        Findings nvarchar(2000) NOT NULL,
        ActionsTaken nvarchar(2000) NOT NULL,
        Pending bit NOT NULL,
        RecordedByUid uniqueidentifier NOT NULL,
        RecordedAtUtc datetime2(3) NOT NULL CONSTRAINT DF_HemovigilanceFollowUp_Date DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_HemovigilanceFollowUp_Uid UNIQUE (FollowUpUid),
        CONSTRAINT FK_HemovigilanceFollowUp_Report FOREIGN KEY (HemovigilanceReportId)
            REFERENCES req.HemovigilanceReport(HemovigilanceReportId)
    );
    CREATE INDEX IX_HemovigilanceFollowUp_Report ON req.HemovigilanceFollowUp(HemovigilanceReportId, FollowUpId DESC);
END;
COMMIT TRANSACTION;
GO
