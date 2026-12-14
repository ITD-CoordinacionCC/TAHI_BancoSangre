USE [BancoSangreDb];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF COL_LENGTH(N'inv.BloodUnit', N'ParentBloodUnitId') IS NULL
BEGIN
    ALTER TABLE inv.BloodUnit ADD ParentBloodUnitId bigint NULL;
    EXEC(N'ALTER TABLE inv.BloodUnit WITH CHECK ADD CONSTRAINT FK_BloodUnit_Parent
        FOREIGN KEY (ParentBloodUnitId) REFERENCES inv.BloodUnit(BloodUnitId)');
END;
IF OBJECT_ID(N'inv.UnitReleaseReview', N'U') IS NULL
BEGIN
    CREATE TABLE inv.UnitReleaseReview
    (
        ReviewUid uniqueidentifier NOT NULL CONSTRAINT PK_UnitReleaseReview PRIMARY KEY,
        BloodUnitId bigint NOT NULL,
        ApprovedUnitVersion binary(8) NOT NULL,
        ApprovedByUid uniqueidentifier NOT NULL,
        ApprovedAtUtc datetime2(3) NOT NULL,
        ValidUntilUtc datetime2(3) NOT NULL,
        ApprovalReference nvarchar(200) NOT NULL,
        CONSTRAINT FK_UnitReleaseReview_Unit FOREIGN KEY (BloodUnitId) REFERENCES inv.BloodUnit(BloodUnitId),
        CONSTRAINT CK_UnitReleaseReview_Dates CHECK (ApprovedAtUtc < ValidUntilUtc),
        CONSTRAINT CK_UnitReleaseReview_Reference CHECK (LEN(LTRIM(RTRIM(ApprovalReference))) > 0)
    );
END;
DENY INSERT, UPDATE, DELETE ON OBJECT::inv.UnitReleaseReview TO BancoSangreApplicationRole;
COMMIT TRANSACTION;
GO
