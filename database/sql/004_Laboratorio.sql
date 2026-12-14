USE [BancoSangreDb];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF COL_LENGTH(N'don.Sample', N'BloodUnitId') IS NULL
BEGIN
    ALTER TABLE don.Sample ALTER COLUMN DonationId bigint NULL;
    ALTER TABLE don.Sample ADD BloodUnitId bigint NULL, HospitalRequestId bigint NULL;
    EXEC(N'ALTER TABLE don.Sample WITH CHECK ADD
        CONSTRAINT FK_Sample_Unit FOREIGN KEY (BloodUnitId) REFERENCES inv.BloodUnit(BloodUnitId),
        CONSTRAINT FK_Sample_Request FOREIGN KEY (HospitalRequestId) REFERENCES req.HospitalRequest(HospitalRequestId),
        CONSTRAINT CK_Sample_Origin CHECK (
            CASE WHEN DonationId IS NULL THEN 0 ELSE 1 END +
            CASE WHEN BloodUnitId IS NULL THEN 0 ELSE 1 END +
            CASE WHEN HospitalRequestId IS NULL THEN 0 ELSE 1 END = 1)');
END;
IF COL_LENGTH(N'don.LaboratoryResult', N'ResultUid') IS NULL
BEGIN
    ALTER TABLE don.LaboratoryResult ADD ResultUid uniqueidentifier NOT NULL
        CONSTRAINT DF_LaboratoryResult_Uid DEFAULT NEWSEQUENTIALID();
    EXEC(N'ALTER TABLE don.LaboratoryResult ADD CONSTRAINT UQ_LaboratoryResult_Uid UNIQUE (ResultUid)');
END;
COMMIT TRANSACTION;
GO
