USE [BancoSangreDb];
GO
IF OBJECT_ID(N'inv.PowerContingencyObservation', N'U') IS NULL
BEGIN
    CREATE TABLE inv.PowerContingencyObservation
    (
        ObservationId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PowerContingencyObservation PRIMARY KEY,
        OperationUid uniqueidentifier NOT NULL CONSTRAINT UQ_PowerContingencyObservation_Operation UNIQUE,
        ConservationIncidentId bigint NOT NULL,
        BackupStatus varchar(20) NOT NULL,
        EquipmentRecovered bit NOT NULL,
        Notes nvarchar(500) NOT NULL,
        RecordedAtUtc datetime2(3) NOT NULL,
        RecordedByUid uniqueidentifier NOT NULL,
        CONSTRAINT FK_PowerContingencyObservation_Incident FOREIGN KEY (ConservationIncidentId)
            REFERENCES inv.ConservationIncident(ConservationIncidentId),
        CONSTRAINT CK_PowerContingencyObservation_Backup CHECK (BackupStatus IN ('ACTIVE', 'FAILED', 'UNKNOWN'))
    );
END;
GO
