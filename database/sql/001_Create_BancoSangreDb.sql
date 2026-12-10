/*
  Banco de Sangre - SQL Server
  Bootstrap inicial de desarrollo. Ejecutar una sola vez sobre una instancia vacía.
  No codifica reglas clínicas de compatibilidad ni autoriza liberaciones por sí solo.
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
GO

IF DB_ID(N'BancoSangreDb') IS NULL
    CREATE DATABASE [BancoSangreDb];
GO
USE [BancoSangreDb];
GO

IF SCHEMA_ID(N'cat') IS NOT NULL
    THROW 51000, 'BancoSangreDb ya tiene el esquema inicial. No se sobrescribió ningún dato.', 1;
GO

CREATE SCHEMA [cat];
GO
CREATE SCHEMA [don];
GO
CREATE SCHEMA [inv];
GO
CREATE SCHEMA [req];
GO
CREATE SCHEMA [wh];
GO
CREATE SCHEMA [intg];
GO
CREATE SCHEMA [audit];
GO

CREATE TABLE cat.ComponentType
(
    ComponentCode varchar(40) NOT NULL CONSTRAINT PK_ComponentType PRIMARY KEY,
    DisplayName nvarchar(100) NOT NULL,
    IsActive bit NOT NULL CONSTRAINT DF_ComponentType_IsActive DEFAULT (1)
);
GO
CREATE TABLE cat.HospitalModule
(
    ModuleCode varchar(20) NOT NULL CONSTRAINT PK_HospitalModule PRIMARY KEY,
    DisplayName nvarchar(100) NOT NULL,
    IsActive bit NOT NULL CONSTRAINT DF_HospitalModule_IsActive DEFAULT (1)
);
GO
CREATE TABLE cat.PreservationPolicy
(
    PreservationPolicyId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PreservationPolicy PRIMARY KEY,
    ComponentCode varchar(40) NOT NULL,
    ProductVariantCode varchar(60) NOT NULL,
    PolicyVersion varchar(30) NOT NULL,
    MinimumCelsius decimal(6,2) NOT NULL,
    MaximumCelsius decimal(6,2) NOT NULL,
    EffectiveFromUtc datetime2(3) NOT NULL,
    EffectiveToUtc datetime2(3) NULL,
    ApprovalReference nvarchar(200) NOT NULL,
    CONSTRAINT FK_PreservationPolicy_Component FOREIGN KEY (ComponentCode) REFERENCES cat.ComponentType(ComponentCode),
    CONSTRAINT CK_PreservationPolicy_Range CHECK (MinimumCelsius <= MaximumCelsius),
    CONSTRAINT UQ_PreservationPolicy_Version UNIQUE (ComponentCode, ProductVariantCode, PolicyVersion),
    CONSTRAINT UQ_PreservationPolicy_UnitMatch UNIQUE (PreservationPolicyId, ComponentCode, ProductVariantCode)
);
GO
CREATE TABLE cat.LaboratoryTestType
(
    LaboratoryTestTypeId smallint IDENTITY(1,1) NOT NULL CONSTRAINT PK_LaboratoryTestType PRIMARY KEY,
    TestCode varchar(40) NOT NULL CONSTRAINT UQ_LaboratoryTestType_Code UNIQUE,
    DisplayName nvarchar(120) NOT NULL,
    IsActive bit NOT NULL CONSTRAINT DF_LaboratoryTestType_IsActive DEFAULT (1)
);
GO

CREATE TABLE don.Donor
(
    DonorId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Donor PRIMARY KEY,
    DonorUid uniqueidentifier NOT NULL CONSTRAINT DF_Donor_Uid DEFAULT (NEWSEQUENTIALID()),
    GivenNames nvarchar(120) NOT NULL,
    FamilyName1 nvarchar(80) NOT NULL,
    FamilyName2 nvarchar(80) NULL,
    BirthDate date NULL,
    ContactPhone nvarchar(30) NULL,
    ContactEmail nvarchar(254) NULL,
    IsActive bit NOT NULL CONSTRAINT DF_Donor_IsActive DEFAULT (1),
    CreatedAtUtc datetime2(3) NOT NULL CONSTRAINT DF_Donor_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedByUid uniqueidentifier NOT NULL,
    UpdatedAtUtc datetime2(3) NULL,
    UpdatedByUid uniqueidentifier NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT UQ_Donor_Uid UNIQUE (DonorUid)
);
GO
CREATE TABLE don.DonorEvaluation
(
    DonorEvaluationId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DonorEvaluation PRIMARY KEY,
    EvaluationUid uniqueidentifier NOT NULL CONSTRAINT DF_DonorEvaluation_Uid DEFAULT (NEWSEQUENTIALID()),
    DonorId bigint NOT NULL,
    EvaluatedAtUtc datetime2(3) NOT NULL,
    Decision varchar(20) NOT NULL,
    DecisionReason nvarchar(500) NULL,
    EvaluatorUid uniqueidentifier NOT NULL,
    CreatedAtUtc datetime2(3) NOT NULL CONSTRAINT DF_DonorEvaluation_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_DonorEvaluation_Uid UNIQUE (EvaluationUid),
    CONSTRAINT FK_DonorEvaluation_Donor FOREIGN KEY (DonorId) REFERENCES don.Donor(DonorId),
    CONSTRAINT UQ_DonorEvaluation_DonorMatch UNIQUE (DonorEvaluationId, DonorId),
    CONSTRAINT CK_DonorEvaluation_Decision CHECK (Decision IN ('ELIGIBLE','DEFERRED','INELIGIBLE')),
    CONSTRAINT CK_DonorEvaluation_Reason CHECK (Decision = 'ELIGIBLE' OR NULLIF(LTRIM(RTRIM(DecisionReason)), N'') IS NOT NULL)
);
GO
CREATE INDEX IX_DonorEvaluation_Donor_Date ON don.DonorEvaluation(DonorId, EvaluatedAtUtc DESC);
GO
CREATE TABLE don.Donation
(
    DonationId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Donation PRIMARY KEY,
    DonationUid uniqueidentifier NOT NULL CONSTRAINT DF_Donation_Uid DEFAULT (NEWSEQUENTIALID()),
    DonorId bigint NOT NULL,
    DonorEvaluationId bigint NOT NULL,
    StartedAtUtc datetime2(3) NOT NULL,
    CompletedAtUtc datetime2(3) NULL,
    Outcome varchar(20) NOT NULL,
    Notes nvarchar(500) NULL,
    RecordedByUid uniqueidentifier NOT NULL,
    CONSTRAINT UQ_Donation_Uid UNIQUE (DonationUid),
    CONSTRAINT FK_Donation_Evaluation_Donor FOREIGN KEY (DonorEvaluationId, DonorId) REFERENCES don.DonorEvaluation(DonorEvaluationId, DonorId),
    CONSTRAINT CK_Donation_Outcome CHECK (Outcome IN ('COMPLETED','INCOMPLETE','STOPPED')),
    CONSTRAINT CK_Donation_Dates CHECK (CompletedAtUtc IS NULL OR CompletedAtUtc >= StartedAtUtc)
);
GO
CREATE INDEX IX_Donation_Donor_Started ON don.Donation(DonorId, StartedAtUtc DESC);
GO
CREATE TABLE don.Sample
(
    SampleId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Sample PRIMARY KEY,
    SampleUid uniqueidentifier NOT NULL CONSTRAINT DF_Sample_Uid DEFAULT (NEWSEQUENTIALID()),
    DonationId bigint NOT NULL,
    SampleTypeCode varchar(40) NOT NULL,
    CollectedAtUtc datetime2(3) NOT NULL,
    Status varchar(20) NOT NULL,
    CONSTRAINT UQ_Sample_Uid UNIQUE (SampleUid),
    CONSTRAINT FK_Sample_Donation FOREIGN KEY (DonationId) REFERENCES don.Donation(DonationId),
    CONSTRAINT CK_Sample_Status CHECK (Status IN ('COLLECTED','IN_ANALYSIS','COMPLETED','REJECTED'))
);
GO
CREATE TABLE don.LaboratoryResult
(
    LaboratoryResultId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_LaboratoryResult PRIMARY KEY,
    SampleId bigint NOT NULL,
    LaboratoryTestTypeId smallint NOT NULL,
    ResultCode varchar(40) NOT NULL,
    ResultValue nvarchar(200) NULL,
    IsFinal bit NOT NULL,
    RecordedAtUtc datetime2(3) NOT NULL,
    RecordedByUid uniqueidentifier NOT NULL,
    SupersedesResultId bigint NULL,
    CorrectionReason nvarchar(500) NULL,
    CONSTRAINT FK_LaboratoryResult_Sample FOREIGN KEY (SampleId) REFERENCES don.Sample(SampleId),
    CONSTRAINT FK_LaboratoryResult_TestType FOREIGN KEY (LaboratoryTestTypeId) REFERENCES cat.LaboratoryTestType(LaboratoryTestTypeId),
    CONSTRAINT FK_LaboratoryResult_Supersedes FOREIGN KEY (SupersedesResultId) REFERENCES don.LaboratoryResult(LaboratoryResultId),
    CONSTRAINT CK_LaboratoryResult_Correction CHECK ((SupersedesResultId IS NULL AND CorrectionReason IS NULL) OR (SupersedesResultId IS NOT NULL AND NULLIF(LTRIM(RTRIM(CorrectionReason)), N'') IS NOT NULL))
);
GO
CREATE INDEX IX_LaboratoryResult_Sample_Test_Date ON don.LaboratoryResult(SampleId, LaboratoryTestTypeId, RecordedAtUtc DESC);
GO

CREATE TABLE inv.StorageLocation
(
    StorageLocationId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_StorageLocation PRIMARY KEY,
    LocationUid uniqueidentifier NOT NULL CONSTRAINT DF_StorageLocation_Uid DEFAULT (NEWSEQUENTIALID()),
    LocationCode varchar(40) NOT NULL,
    DisplayName nvarchar(120) NOT NULL,
    LocationType varchar(30) NOT NULL,
    IsActive bit NOT NULL CONSTRAINT DF_StorageLocation_IsActive DEFAULT (1),
    CONSTRAINT UQ_StorageLocation_Uid UNIQUE (LocationUid),
    CONSTRAINT UQ_StorageLocation_Code UNIQUE (LocationCode),
    CONSTRAINT CK_StorageLocation_Type CHECK (LocationType IN ('REFRIGERATOR','FREEZER','ROOM','QUARANTINE','EMERGENCY_READY','TRANSIT'))
);
GO
CREATE TABLE inv.RefrigerationEquipment
(
    EquipmentId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_RefrigerationEquipment PRIMARY KEY,
    EquipmentUid uniqueidentifier NOT NULL CONSTRAINT DF_Equipment_Uid DEFAULT (NEWSEQUENTIALID()),
    EquipmentCode varchar(40) NOT NULL,
    DisplayName nvarchar(120) NOT NULL,
    EquipmentType varchar(30) NOT NULL,
    StorageLocationId int NULL,
    OperationalStatus varchar(20) NOT NULL,
    BackupPowerStatus varchar(20) NOT NULL CONSTRAINT DF_Equipment_Backup DEFAULT ('UNKNOWN'),
    IsActive bit NOT NULL CONSTRAINT DF_Equipment_IsActive DEFAULT (1),
    CONSTRAINT UQ_Equipment_Uid UNIQUE (EquipmentUid),
    CONSTRAINT UQ_Equipment_Code UNIQUE (EquipmentCode),
    CONSTRAINT FK_Equipment_Location FOREIGN KEY (StorageLocationId) REFERENCES inv.StorageLocation(StorageLocationId),
    CONSTRAINT CK_Equipment_Status CHECK (OperationalStatus IN ('OPERATIONAL','WARNING','OUT_OF_SERVICE','MAINTENANCE')),
    CONSTRAINT CK_Equipment_Backup CHECK (BackupPowerStatus IN ('AVAILABLE','ACTIVE','FAILED','UNKNOWN'))
);
GO
CREATE TABLE inv.TemperatureReading
(
    TemperatureReadingId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_TemperatureReading PRIMARY KEY,
    EquipmentId int NOT NULL,
    MeasuredAtUtc datetime2(3) NOT NULL,
    TemperatureCelsius decimal(6,2) NOT NULL,
    SourceCode varchar(40) NOT NULL,
    SourceEventUid uniqueidentifier NOT NULL,
    ReceivedAtUtc datetime2(3) NOT NULL CONSTRAINT DF_TemperatureReading_Received DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT FK_TemperatureReading_Equipment FOREIGN KEY (EquipmentId) REFERENCES inv.RefrigerationEquipment(EquipmentId),
    CONSTRAINT UQ_TemperatureReading_Source UNIQUE (EquipmentId, SourceEventUid)
);
GO
CREATE INDEX IX_TemperatureReading_Equipment_Date ON inv.TemperatureReading(EquipmentId, MeasuredAtUtc DESC);
GO
CREATE TABLE inv.EquipmentMaintenance
(
    EquipmentMaintenanceId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_EquipmentMaintenance PRIMARY KEY,
    EquipmentId int NOT NULL,
    MaintenanceType varchar(30) NOT NULL,
    ScheduledAtUtc datetime2(3) NULL,
    PerformedAtUtc datetime2(3) NULL,
    ResultCode varchar(30) NOT NULL,
    Notes nvarchar(1000) NULL,
    RecordedByUid uniqueidentifier NOT NULL,
    CONSTRAINT FK_EquipmentMaintenance_Equipment FOREIGN KEY (EquipmentId) REFERENCES inv.RefrigerationEquipment(EquipmentId),
    CONSTRAINT CK_EquipmentMaintenance_Type CHECK (MaintenanceType IN ('PREVENTIVE','CORRECTIVE','CALIBRATION','INSPECTION')),
    CONSTRAINT CK_EquipmentMaintenance_Result CHECK (ResultCode IN ('SCHEDULED','COMPLETED','FAILED','CANCELLED'))
);
GO
CREATE TABLE inv.ConservationIncident
(
    ConservationIncidentId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ConservationIncident PRIMARY KEY,
    IncidentUid uniqueidentifier NOT NULL CONSTRAINT DF_ConservationIncident_Uid DEFAULT (NEWSEQUENTIALID()),
    EquipmentId int NULL,
    IncidentType varchar(30) NOT NULL,
    StartedAtUtc datetime2(3) NOT NULL,
    ResolvedAtUtc datetime2(3) NULL,
    Description nvarchar(1000) NOT NULL,
    Resolution nvarchar(1000) NULL,
    RecordedByUid uniqueidentifier NOT NULL,
    CONSTRAINT UQ_ConservationIncident_Uid UNIQUE (IncidentUid),
    CONSTRAINT FK_ConservationIncident_Equipment FOREIGN KEY (EquipmentId) REFERENCES inv.RefrigerationEquipment(EquipmentId),
    CONSTRAINT CK_ConservationIncident_Type CHECK (IncidentType IN ('TEMPERATURE','POWER_FAILURE','EQUIPMENT_FAILURE','SENSOR_FAILURE','OTHER')),
    CONSTRAINT CK_ConservationIncident_Dates CHECK (ResolvedAtUtc IS NULL OR ResolvedAtUtc >= StartedAtUtc)
);
GO
CREATE TABLE inv.BloodUnit
(
    BloodUnitId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_BloodUnit PRIMARY KEY,
    UnitUid uniqueidentifier NOT NULL CONSTRAINT DF_BloodUnit_Uid DEFAULT (NEWSEQUENTIALID()),
    DonationId bigint NULL,
    UnitNumber varchar(60) NOT NULL,
    ComponentCode varchar(40) NOT NULL,
    ProductVariantCode varchar(60) NOT NULL,
    PreservationPolicyId int NOT NULL,
    ABOGroup varchar(2) NULL,
    RhD varchar(3) NULL,
    BloodGroupVerifiedAtUtc datetime2(3) NULL,
    CollectedAtUtc datetime2(3) NOT NULL,
    ExpiresAtUtc datetime2(3) NOT NULL,
    Status varchar(24) NOT NULL,
    CurrentLocationId int NULL,
    CreatedAtUtc datetime2(3) NOT NULL CONSTRAINT DF_BloodUnit_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedByUid uniqueidentifier NOT NULL,
    RowVersion rowversion NOT NULL,
    CONSTRAINT UQ_BloodUnit_Uid UNIQUE (UnitUid),
    CONSTRAINT UQ_BloodUnit_Number UNIQUE (UnitNumber),
    CONSTRAINT FK_BloodUnit_Donation FOREIGN KEY (DonationId) REFERENCES don.Donation(DonationId),
    CONSTRAINT FK_BloodUnit_Component FOREIGN KEY (ComponentCode) REFERENCES cat.ComponentType(ComponentCode),
    CONSTRAINT FK_BloodUnit_PreservationPolicy FOREIGN KEY (PreservationPolicyId, ComponentCode, ProductVariantCode) REFERENCES cat.PreservationPolicy(PreservationPolicyId, ComponentCode, ProductVariantCode),
    CONSTRAINT FK_BloodUnit_Location FOREIGN KEY (CurrentLocationId) REFERENCES inv.StorageLocation(StorageLocationId),
    CONSTRAINT CK_BloodUnit_ABO CHECK (ABOGroup IS NULL OR ABOGroup IN ('O','A','B','AB')),
    CONSTRAINT CK_BloodUnit_Rh CHECK (RhD IS NULL OR RhD IN ('POS','NEG')),
    CONSTRAINT CK_BloodUnit_GroupVerification CHECK ((ABOGroup IS NULL AND RhD IS NULL AND BloodGroupVerifiedAtUtc IS NULL) OR (ABOGroup IS NOT NULL AND RhD IS NOT NULL AND BloodGroupVerifiedAtUtc IS NOT NULL)),
    CONSTRAINT CK_BloodUnit_Status CHECK (Status IN ('PENDING_TESTS','AVAILABLE','EXPIRED','DISCARDED','DELIVERED')),
    CONSTRAINT CK_BloodUnit_Dates CHECK (ExpiresAtUtc > CollectedAtUtc)
);
GO
CREATE INDEX IX_BloodUnit_Availability ON inv.BloodUnit(ComponentCode, ABOGroup, RhD, ExpiresAtUtc) INCLUDE (UnitUid, CurrentLocationId, Status);
GO
CREATE TABLE inv.UnitMovement
(
    UnitMovementId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_UnitMovement PRIMARY KEY,
    BloodUnitId bigint NOT NULL,
    FromLocationId int NULL,
    ToLocationId int NOT NULL,
    MovementType varchar(24) NOT NULL,
    MovedAtUtc datetime2(3) NOT NULL,
    PerformedByUid uniqueidentifier NOT NULL,
    Reason nvarchar(500) NULL,
    CONSTRAINT FK_UnitMovement_Unit FOREIGN KEY (BloodUnitId) REFERENCES inv.BloodUnit(BloodUnitId),
    CONSTRAINT FK_UnitMovement_From FOREIGN KEY (FromLocationId) REFERENCES inv.StorageLocation(StorageLocationId),
    CONSTRAINT FK_UnitMovement_To FOREIGN KEY (ToLocationId) REFERENCES inv.StorageLocation(StorageLocationId),
    CONSTRAINT CK_UnitMovement_Type CHECK (MovementType IN ('RECEIVED','TRANSFERRED','RESERVED','RELEASED','DELIVERED','RETURNED','DISCARDED'))
);
GO
CREATE INDEX IX_UnitMovement_Unit_Date ON inv.UnitMovement(BloodUnitId, MovedAtUtc DESC);
GO
CREATE TABLE inv.UnitBlock
(
    UnitBlockId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_UnitBlock PRIMARY KEY,
    BloodUnitId bigint NOT NULL,
    ConservationIncidentId bigint NULL,
    ReasonCode varchar(40) NOT NULL,
    Reason nvarchar(500) NOT NULL,
    BlockedAtUtc datetime2(3) NOT NULL,
    ReleasedAtUtc datetime2(3) NULL,
    BlockedByUid uniqueidentifier NOT NULL,
    ReleasedByUid uniqueidentifier NULL,
    CONSTRAINT FK_UnitBlock_Unit FOREIGN KEY (BloodUnitId) REFERENCES inv.BloodUnit(BloodUnitId),
    CONSTRAINT FK_UnitBlock_Incident FOREIGN KEY (ConservationIncidentId) REFERENCES inv.ConservationIncident(ConservationIncidentId),
    CONSTRAINT CK_UnitBlock_Release CHECK ((ReleasedAtUtc IS NULL AND ReleasedByUid IS NULL) OR (ReleasedAtUtc IS NOT NULL AND ReleasedByUid IS NOT NULL))
);
GO
CREATE INDEX IX_UnitBlock_Active ON inv.UnitBlock(BloodUnitId) WHERE ReleasedAtUtc IS NULL;
GO
CREATE TABLE inv.ConservationIncidentUnit
(
    ConservationIncidentId bigint NOT NULL,
    BloodUnitId bigint NOT NULL,
    AssessmentStatus varchar(24) NOT NULL,
    AssessmentNotes nvarchar(1000) NULL,
    AssessedAtUtc datetime2(3) NULL,
    AssessedByUid uniqueidentifier NULL,
    CONSTRAINT PK_ConservationIncidentUnit PRIMARY KEY (ConservationIncidentId, BloodUnitId),
    CONSTRAINT FK_IncidentUnit_Incident FOREIGN KEY (ConservationIncidentId) REFERENCES inv.ConservationIncident(ConservationIncidentId),
    CONSTRAINT FK_IncidentUnit_Unit FOREIGN KEY (BloodUnitId) REFERENCES inv.BloodUnit(BloodUnitId),
    CONSTRAINT CK_IncidentUnit_Status CHECK (AssessmentStatus IN ('PENDING','QUARANTINED','CLEARED','DISCARDED'))
);
GO
CREATE TABLE req.HospitalRequest
(
    HospitalRequestId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_HospitalRequest PRIMARY KEY,
    RequestUid uniqueidentifier NOT NULL CONSTRAINT DF_HospitalRequest_Uid DEFAULT (NEWSEQUENTIALID()),
    SourceModuleCode varchar(20) NOT NULL,
    SourceRequestUid uniqueidentifier NOT NULL,
    PayloadHash binary(32) NOT NULL,
    PatientUid uniqueidentifier NOT NULL,
    TriageUid uniqueidentifier NULL,
    ParentRequestId bigint NULL,
    Priority varchar(12) NOT NULL,
    Status varchar(24) NOT NULL,
    ReceivedAtUtc datetime2(3) NOT NULL CONSTRAINT DF_HospitalRequest_Received DEFAULT (SYSUTCDATETIME()),
    RequestedByUid uniqueidentifier NOT NULL,
    CONSTRAINT UQ_HospitalRequest_Uid UNIQUE (RequestUid),
    CONSTRAINT UQ_HospitalRequest_Source UNIQUE (SourceModuleCode, SourceRequestUid),
    CONSTRAINT FK_HospitalRequest_Module FOREIGN KEY (SourceModuleCode) REFERENCES cat.HospitalModule(ModuleCode),
    CONSTRAINT FK_HospitalRequest_Parent FOREIGN KEY (ParentRequestId) REFERENCES req.HospitalRequest(HospitalRequestId),
    CONSTRAINT CK_HospitalRequest_Priority CHECK (Priority IN ('NORMAL','URGENTE')),
    CONSTRAINT CK_HospitalRequest_Status CHECK (Status IN ('RECEIVED','UNDER_REVIEW','ACCEPTED','CORRECTION_REQUIRED','REJECTED','PARTIALLY_FULFILLED','FULFILLED','CANCELLED'))
);
GO
CREATE INDEX IX_HospitalRequest_Status_Date ON req.HospitalRequest(Status, ReceivedAtUtc DESC);
GO
CREATE TABLE req.RequestStatusHistory
(
    RequestStatusHistoryId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_RequestStatusHistory PRIMARY KEY,
    HospitalRequestId bigint NOT NULL,
    PreviousStatus varchar(24) NULL,
    NewStatus varchar(24) NOT NULL,
    ChangedAtUtc datetime2(3) NOT NULL,
    ChangedByUid uniqueidentifier NOT NULL,
    Reason nvarchar(500) NULL,
    CONSTRAINT FK_RequestStatusHistory_Request FOREIGN KEY (HospitalRequestId) REFERENCES req.HospitalRequest(HospitalRequestId)
);
GO
CREATE INDEX IX_RequestStatusHistory_Request_Date ON req.RequestStatusHistory(HospitalRequestId, ChangedAtUtc DESC);
GO
CREATE TABLE req.HospitalRequestLine
(
    HospitalRequestLineId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_HospitalRequestLine PRIMARY KEY,
    RequestLineUid uniqueidentifier NOT NULL CONSTRAINT DF_HospitalRequestLine_Uid DEFAULT (NEWSEQUENTIALID()),
    HospitalRequestId bigint NOT NULL,
    ComponentCode varchar(40) NOT NULL,
    RequestedQuantity int NOT NULL,
    LineStatus varchar(24) NOT NULL,
    CONSTRAINT UQ_HospitalRequestLine_Uid UNIQUE (RequestLineUid),
    CONSTRAINT FK_RequestLine_Request FOREIGN KEY (HospitalRequestId) REFERENCES req.HospitalRequest(HospitalRequestId),
    CONSTRAINT FK_RequestLine_Component FOREIGN KEY (ComponentCode) REFERENCES cat.ComponentType(ComponentCode),
    CONSTRAINT CK_RequestLine_Quantity CHECK (RequestedQuantity > 0),
    CONSTRAINT CK_RequestLine_Status CHECK (LineStatus IN ('PENDING','ACCEPTED','REJECTED','PARTIALLY_FULFILLED','FULFILLED','CANCELLED'))
);
GO
CREATE TABLE req.RequestCancellation
(
    RequestCancellationId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_RequestCancellation PRIMARY KEY,
    CancellationUid uniqueidentifier NOT NULL CONSTRAINT DF_RequestCancellation_Uid DEFAULT (NEWSEQUENTIALID()),
    HospitalRequestId bigint NOT NULL,
    Reason nvarchar(500) NOT NULL,
    RequestedAtUtc datetime2(3) NOT NULL,
    RequestedByUid uniqueidentifier NOT NULL,
    CONSTRAINT UQ_RequestCancellation_Uid UNIQUE (CancellationUid),
    CONSTRAINT FK_RequestCancellation_Request FOREIGN KEY (HospitalRequestId) REFERENCES req.HospitalRequest(HospitalRequestId)
);
GO
CREATE TABLE req.RequestCancellationLine
(
    RequestCancellationId bigint NOT NULL,
    HospitalRequestLineId bigint NOT NULL,
    CancelledQuantity int NOT NULL,
    CONSTRAINT PK_RequestCancellationLine PRIMARY KEY (RequestCancellationId, HospitalRequestLineId),
    CONSTRAINT FK_RequestCancellationLine_Cancellation FOREIGN KEY (RequestCancellationId) REFERENCES req.RequestCancellation(RequestCancellationId),
    CONSTRAINT FK_RequestCancellationLine_Line FOREIGN KEY (HospitalRequestLineId) REFERENCES req.HospitalRequestLine(HospitalRequestLineId),
    CONSTRAINT CK_RequestCancellationLine_Quantity CHECK (CancelledQuantity > 0)
);
GO
CREATE TABLE req.CompatibilityAssessment
(
    CompatibilityAssessmentId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_CompatibilityAssessment PRIMARY KEY,
    AssessmentUid uniqueidentifier NOT NULL CONSTRAINT DF_CompatibilityAssessment_Uid DEFAULT (NEWSEQUENTIALID()),
    HospitalRequestLineId bigint NOT NULL,
    BloodUnitId bigint NOT NULL,
    AssessmentType varchar(24) NOT NULL,
    Result varchar(24) NOT NULL,
    TestedAtUtc datetime2(3) NOT NULL,
    PerformedByUid uniqueidentifier NOT NULL,
    ProtocolVersion varchar(40) NOT NULL,
    Notes nvarchar(500) NULL,
    CONSTRAINT UQ_CompatibilityAssessment_Uid UNIQUE (AssessmentUid),
    CONSTRAINT FK_CompatibilityAssessment_Line FOREIGN KEY (HospitalRequestLineId) REFERENCES req.HospitalRequestLine(HospitalRequestLineId),
    CONSTRAINT FK_CompatibilityAssessment_Unit FOREIGN KEY (BloodUnitId) REFERENCES inv.BloodUnit(BloodUnitId),
    CONSTRAINT CK_CompatibilityAssessment_Type CHECK (AssessmentType IN ('ABO_RH_CHECK','RAPID_ABO','CROSSMATCH','OTHER')),
    CONSTRAINT CK_CompatibilityAssessment_Result CHECK (Result IN ('PENDING','COMPATIBLE','INCOMPATIBLE','INDETERMINATE','NOT_REQUIRED_BY_APPROVED_PROTOCOL'))
);
GO
CREATE INDEX IX_CompatibilityAssessment_Line_Unit_Date ON req.CompatibilityAssessment(HospitalRequestLineId, BloodUnitId, TestedAtUtc DESC);
GO
CREATE TABLE req.UnitReservation
(
    UnitReservationId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_UnitReservation PRIMARY KEY,
    ReservationUid uniqueidentifier NOT NULL CONSTRAINT DF_UnitReservation_Uid DEFAULT (NEWSEQUENTIALID()),
    HospitalRequestLineId bigint NOT NULL,
    BloodUnitId bigint NOT NULL,
    Status varchar(16) NOT NULL,
    ReservedAtUtc datetime2(3) NOT NULL,
    ReleasedAtUtc datetime2(3) NULL,
    ReservedByUid uniqueidentifier NOT NULL,
    ReleasedByUid uniqueidentifier NULL,
    CONSTRAINT UQ_UnitReservation_Uid UNIQUE (ReservationUid),
    CONSTRAINT FK_UnitReservation_Line FOREIGN KEY (HospitalRequestLineId) REFERENCES req.HospitalRequestLine(HospitalRequestLineId),
    CONSTRAINT FK_UnitReservation_Unit FOREIGN KEY (BloodUnitId) REFERENCES inv.BloodUnit(BloodUnitId),
    CONSTRAINT CK_UnitReservation_Status CHECK (Status IN ('ACTIVE','RELEASED','CONSUMED','EXPIRED')),
    CONSTRAINT CK_UnitReservation_Lifecycle CHECK ((Status = 'ACTIVE' AND ReleasedAtUtc IS NULL AND ReleasedByUid IS NULL) OR (Status <> 'ACTIVE' AND ReleasedAtUtc IS NOT NULL AND ReleasedByUid IS NOT NULL))
);
GO
CREATE UNIQUE INDEX UX_UnitReservation_ActiveUnit ON req.UnitReservation(BloodUnitId) WHERE Status = 'ACTIVE';
GO
CREATE VIEW inv.vw_AvailableBloodUnit
AS
    SELECT u.UnitUid, u.ComponentCode, u.ABOGroup, u.RhD, u.ExpiresAtUtc,
           l.LocationUid, l.LocationCode, l.LocationType
    FROM inv.BloodUnit AS u
    INNER JOIN inv.StorageLocation AS l ON l.StorageLocationId = u.CurrentLocationId AND l.IsActive = 1
    INNER JOIN cat.PreservationPolicy AS p ON p.PreservationPolicyId = u.PreservationPolicyId
    WHERE u.Status = 'AVAILABLE'
      AND u.ABOGroup IS NOT NULL AND u.RhD IS NOT NULL
      AND p.ComponentCode = u.ComponentCode AND p.ProductVariantCode = u.ProductVariantCode
      AND u.ExpiresAtUtc > SYSUTCDATETIME()
      AND p.EffectiveFromUtc <= SYSUTCDATETIME()
      AND (p.EffectiveToUtc IS NULL OR p.EffectiveToUtc > SYSUTCDATETIME())
      AND NOT EXISTS (SELECT 1 FROM inv.UnitBlock AS b WHERE b.BloodUnitId = u.BloodUnitId AND b.ReleasedAtUtc IS NULL)
      AND NOT EXISTS (SELECT 1 FROM req.UnitReservation AS r WHERE r.BloodUnitId = u.BloodUnitId AND r.Status = 'ACTIVE');
GO
CREATE TABLE req.EmergencyRelease
(
    EmergencyReleaseId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_EmergencyRelease PRIMARY KEY,
    EmergencyReleaseUid uniqueidentifier NOT NULL CONSTRAINT DF_EmergencyRelease_Uid DEFAULT (NEWSEQUENTIALID()),
    HospitalRequestId bigint NOT NULL,
    ReleaseMode varchar(24) NOT NULL,
    Reason nvarchar(1000) NOT NULL,
    RequestingClinicianUid uniqueidentifier NOT NULL,
    BloodBankAuthorizerUid uniqueidentifier NOT NULL,
    ProtocolVersion varchar(40) NOT NULL,
    RequestedAtUtc datetime2(3) NOT NULL,
    AuthorizedAtUtc datetime2(3) NOT NULL,
    Status varchar(20) NOT NULL,
    CONSTRAINT UQ_EmergencyRelease_Uid UNIQUE (EmergencyReleaseUid),
    CONSTRAINT FK_EmergencyRelease_Request FOREIGN KEY (HospitalRequestId) REFERENCES req.HospitalRequest(HospitalRequestId),
    CONSTRAINT CK_EmergencyRelease_Mode CHECK (ReleaseMode IN ('READY_STOCK_FAST_TRACK','EARLY_COMPATIBILITY_PENDING')),
    CONSTRAINT CK_EmergencyRelease_Status CHECK (Status IN ('AUTHORIZED','PARTIALLY_ISSUED','ISSUED','CANCELLED')),
    CONSTRAINT CK_EmergencyRelease_Approval CHECK (AuthorizedAtUtc >= RequestedAtUtc AND NULLIF(LTRIM(RTRIM(Reason)), N'') IS NOT NULL)
);
GO
CREATE TABLE req.EmergencyReleaseUnit
(
    EmergencyReleaseUnitId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_EmergencyReleaseUnit PRIMARY KEY,
    EmergencyReleaseId bigint NOT NULL,
    BloodUnitId bigint NOT NULL,
    CompatibilityPending bit NOT NULL,
    CONSTRAINT FK_EmergencyReleaseUnit_Release FOREIGN KEY (EmergencyReleaseId) REFERENCES req.EmergencyRelease(EmergencyReleaseId),
    CONSTRAINT FK_EmergencyReleaseUnit_Unit FOREIGN KEY (BloodUnitId) REFERENCES inv.BloodUnit(BloodUnitId),
    CONSTRAINT UQ_EmergencyReleaseUnit_Unit UNIQUE (BloodUnitId)
);
GO
CREATE TABLE req.Delivery
(
    DeliveryId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Delivery PRIMARY KEY,
    DeliveryUid uniqueidentifier NOT NULL CONSTRAINT DF_Delivery_Uid DEFAULT (NEWSEQUENTIALID()),
    SourceDeliveryUid uniqueidentifier NOT NULL,
    HospitalRequestId bigint NOT NULL,
    DeliveredAtUtc datetime2(3) NOT NULL,
    DeliveredByUid uniqueidentifier NOT NULL,
    Status varchar(20) NOT NULL,
    CONSTRAINT UQ_Delivery_Uid UNIQUE (DeliveryUid),
    CONSTRAINT UQ_Delivery_Source UNIQUE (SourceDeliveryUid),
    CONSTRAINT FK_Delivery_Request FOREIGN KEY (HospitalRequestId) REFERENCES req.HospitalRequest(HospitalRequestId),
    CONSTRAINT CK_Delivery_Status CHECK (Status IN ('ISSUED','RECEIVED','PARTIAL_RECEIPT','CANCELLED'))
);
GO
CREATE TABLE req.DeliveryUnit
(
    DeliveryUnitId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DeliveryUnit PRIMARY KEY,
    DeliveryId bigint NOT NULL,
    HospitalRequestLineId bigint NOT NULL,
    BloodUnitId bigint NOT NULL,
    UnitReservationId bigint NULL,
    EmergencyReleaseUnitId bigint NULL,
    CONSTRAINT FK_DeliveryUnit_Delivery FOREIGN KEY (DeliveryId) REFERENCES req.Delivery(DeliveryId),
    CONSTRAINT FK_DeliveryUnit_Line FOREIGN KEY (HospitalRequestLineId) REFERENCES req.HospitalRequestLine(HospitalRequestLineId),
    CONSTRAINT FK_DeliveryUnit_Unit FOREIGN KEY (BloodUnitId) REFERENCES inv.BloodUnit(BloodUnitId),
    CONSTRAINT FK_DeliveryUnit_Reservation FOREIGN KEY (UnitReservationId) REFERENCES req.UnitReservation(UnitReservationId),
    CONSTRAINT FK_DeliveryUnit_Emergency FOREIGN KEY (EmergencyReleaseUnitId) REFERENCES req.EmergencyReleaseUnit(EmergencyReleaseUnitId),
    CONSTRAINT UQ_DeliveryUnit_Unit UNIQUE (BloodUnitId),
    CONSTRAINT CK_DeliveryUnit_Path CHECK ((UnitReservationId IS NOT NULL AND EmergencyReleaseUnitId IS NULL) OR (UnitReservationId IS NULL AND EmergencyReleaseUnitId IS NOT NULL))
);
GO
CREATE TABLE req.Receipt
(
    ReceiptId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Receipt PRIMARY KEY,
    DeliveryUnitId bigint NOT NULL,
    SourceReceiptUid uniqueidentifier NOT NULL,
    ReceivedAtUtc datetime2(3) NOT NULL,
    ReceivedByUid uniqueidentifier NOT NULL,
    ResultCode varchar(24) NOT NULL,
    Notes nvarchar(500) NULL,
    CONSTRAINT FK_Receipt_DeliveryUnit FOREIGN KEY (DeliveryUnitId) REFERENCES req.DeliveryUnit(DeliveryUnitId),
    CONSTRAINT UQ_Receipt_Source UNIQUE (SourceReceiptUid),
    CONSTRAINT UQ_Receipt_DeliveryUnit UNIQUE (DeliveryUnitId),
    CONSTRAINT CK_Receipt_Result CHECK (ResultCode IN ('RECEIVED','DAMAGED','MISSING','OTHER'))
);
GO
CREATE TABLE req.UnitOutcome
(
    UnitOutcomeId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_UnitOutcome PRIMARY KEY,
    DeliveryUnitId bigint NOT NULL,
    SourceOutcomeUid uniqueidentifier NOT NULL,
    OutcomeCode varchar(24) NOT NULL,
    ReportedAtUtc datetime2(3) NOT NULL,
    ReportedByUid uniqueidentifier NOT NULL,
    Notes nvarchar(1000) NULL,
    CONSTRAINT FK_UnitOutcome_DeliveryUnit FOREIGN KEY (DeliveryUnitId) REFERENCES req.DeliveryUnit(DeliveryUnitId),
    CONSTRAINT UQ_UnitOutcome_Source UNIQUE (SourceOutcomeUid),
    CONSTRAINT CK_UnitOutcome_Code CHECK (OutcomeCode IN ('TRANSFUSED','RETURNED','DISCARDED','TRANSFERRED','NOT_USED','UNKNOWN'))
);
GO
CREATE TABLE req.ReturnRequest
(
    ReturnRequestId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReturnRequest PRIMARY KEY,
    ReturnRequestUid uniqueidentifier NOT NULL CONSTRAINT DF_ReturnRequest_Uid DEFAULT (NEWSEQUENTIALID()),
    DeliveryUnitId bigint NOT NULL,
    SourceModuleCode varchar(20) NOT NULL,
    SourceReturnUid uniqueidentifier NOT NULL,
    Reason nvarchar(500) NOT NULL,
    Status varchar(20) NOT NULL,
    RequestedAtUtc datetime2(3) NOT NULL,
    ResolvedAtUtc datetime2(3) NULL,
    ResolutionCode varchar(24) NULL,
    ResolvedByUid uniqueidentifier NULL,
    CONSTRAINT UQ_ReturnRequest_Uid UNIQUE (ReturnRequestUid),
    CONSTRAINT UQ_ReturnRequest_Source UNIQUE (SourceModuleCode, SourceReturnUid),
    CONSTRAINT FK_ReturnRequest_DeliveryUnit FOREIGN KEY (DeliveryUnitId) REFERENCES req.DeliveryUnit(DeliveryUnitId),
    CONSTRAINT FK_ReturnRequest_Module FOREIGN KEY (SourceModuleCode) REFERENCES cat.HospitalModule(ModuleCode),
    CONSTRAINT CK_ReturnRequest_Status CHECK (Status IN ('REQUESTED','RECEIVED_FOR_REVIEW','ACCEPTED','REJECTED','DISPOSED'))
);
GO
CREATE TABLE req.HemovigilanceReport
(
    HemovigilanceReportId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_HemovigilanceReport PRIMARY KEY,
    ReportUid uniqueidentifier NOT NULL CONSTRAINT DF_HemovigilanceReport_Uid DEFAULT (NEWSEQUENTIALID()),
    SourceModuleCode varchar(20) NOT NULL,
    SourceReportUid uniqueidentifier NOT NULL,
    HospitalRequestId bigint NULL,
    PatientUid uniqueidentifier NULL,
    EventTypeCode varchar(40) NOT NULL,
    Description nvarchar(2000) NOT NULL,
    Status varchar(20) NOT NULL,
    ReportedAtUtc datetime2(3) NOT NULL,
    ClosedAtUtc datetime2(3) NULL,
    ClosedByUid uniqueidentifier NULL,
    Resolution nvarchar(2000) NULL,
    CONSTRAINT UQ_HemovigilanceReport_Uid UNIQUE (ReportUid),
    CONSTRAINT UQ_HemovigilanceReport_Source UNIQUE (SourceModuleCode, SourceReportUid),
    CONSTRAINT FK_HemovigilanceReport_Module FOREIGN KEY (SourceModuleCode) REFERENCES cat.HospitalModule(ModuleCode),
    CONSTRAINT FK_HemovigilanceReport_Request FOREIGN KEY (HospitalRequestId) REFERENCES req.HospitalRequest(HospitalRequestId),
    CONSTRAINT CK_HemovigilanceReport_Status CHECK (Status IN ('OPEN','INVESTIGATING','RESOLVED','CLOSED'))
);
GO
CREATE TABLE req.HemovigilanceReportUnit
(
    HemovigilanceReportId bigint NOT NULL,
    BloodUnitId bigint NOT NULL,
    CONSTRAINT PK_HemovigilanceReportUnit PRIMARY KEY (HemovigilanceReportId, BloodUnitId),
    CONSTRAINT FK_HemovigilanceReportUnit_Report FOREIGN KEY (HemovigilanceReportId) REFERENCES req.HemovigilanceReport(HemovigilanceReportId),
    CONSTRAINT FK_HemovigilanceReportUnit_Unit FOREIGN KEY (BloodUnitId) REFERENCES inv.BloodUnit(BloodUnitId)
);
GO

CREATE TABLE wh.WarehouseRequisition
(
    WarehouseRequisitionId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_WarehouseRequisition PRIMARY KEY,
    RequisitionUid uniqueidentifier NOT NULL CONSTRAINT DF_WarehouseRequisition_Uid DEFAULT (NEWSEQUENTIALID()),
    DraftUid uniqueidentifier NOT NULL,
    OfficialAreaUid uniqueidentifier NOT NULL,
    OriginModuleCode varchar(20) NOT NULL CONSTRAINT DF_WarehouseRequisition_Module DEFAULT ('BS'),
    Priority varchar(12) NOT NULL,
    PayloadHash binary(32) NOT NULL,
    PayloadJson nvarchar(max) NOT NULL,
    Status varchar(24) NOT NULL,
    CreatedByUid uniqueidentifier NOT NULL,
    ConfirmedByUid uniqueidentifier NULL,
    CreatedAtUtc datetime2(3) NOT NULL CONSTRAINT DF_WarehouseRequisition_Created DEFAULT (SYSUTCDATETIME()),
    ConfirmedAtUtc datetime2(3) NULL,
    WarehouseUid uniqueidentifier NULL,
    WarehouseFolio nvarchar(60) NULL,
    LastHttpStatus smallint NULL,
    LastFailureCode varchar(60) NULL,
    CONSTRAINT UQ_WarehouseRequisition_Uid UNIQUE (RequisitionUid),
    CONSTRAINT UQ_WarehouseRequisition_Draft UNIQUE (DraftUid),
    CONSTRAINT FK_WarehouseRequisition_Module FOREIGN KEY (OriginModuleCode) REFERENCES cat.HospitalModule(ModuleCode),
    CONSTRAINT CK_WarehouseRequisition_Priority CHECK (Priority IN ('NORMAL','URGENTE')),
    CONSTRAINT CK_WarehouseRequisition_Status CHECK (Status IN ('DRAFT','PENDING_CONFIRMATION','REGISTERED','REQUIRES_REVIEW','CANCELLED')),
    CONSTRAINT CK_WarehouseRequisition_Json CHECK (ISJSON(PayloadJson) = 1)
);
GO
CREATE TABLE wh.WarehouseRequisitionLine
(
    WarehouseRequisitionLineId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_WarehouseRequisitionLine PRIMARY KEY,
    WarehouseRequisitionId bigint NOT NULL,
    WarehouseItemKey varchar(80) NOT NULL,
    Quantity int NOT NULL,
    BaseUnitCode varchar(20) NOT NULL,
    CONSTRAINT FK_WarehouseRequisitionLine_Header FOREIGN KEY (WarehouseRequisitionId) REFERENCES wh.WarehouseRequisition(WarehouseRequisitionId),
    CONSTRAINT CK_WarehouseRequisitionLine_Quantity CHECK (Quantity > 0)
);
GO
CREATE INDEX IX_WarehouseRequisition_Status_Date ON wh.WarehouseRequisition(Status, CreatedAtUtc DESC);
GO

CREATE TABLE intg.OutboxMessage
(
    OutboxMessageId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_OutboxMessage PRIMARY KEY,
    MessageUid uniqueidentifier NOT NULL CONSTRAINT DF_OutboxMessage_Uid DEFAULT (NEWSEQUENTIALID()),
    AggregateType varchar(80) NOT NULL,
    AggregateUid uniqueidentifier NOT NULL,
    EventType varchar(120) NOT NULL,
    PayloadJson nvarchar(max) NOT NULL,
    OccurredAtUtc datetime2(3) NOT NULL,
    PublishedAtUtc datetime2(3) NULL,
    Attempts int NOT NULL CONSTRAINT DF_OutboxMessage_Attempts DEFAULT (0),
    LastError nvarchar(1000) NULL,
    CONSTRAINT UQ_OutboxMessage_Uid UNIQUE (MessageUid),
    CONSTRAINT CK_OutboxMessage_Json CHECK (ISJSON(PayloadJson) = 1),
    CONSTRAINT CK_OutboxMessage_Attempts CHECK (Attempts >= 0)
);
GO
CREATE INDEX IX_OutboxMessage_Pending ON intg.OutboxMessage(OccurredAtUtc) WHERE PublishedAtUtc IS NULL;
GO
CREATE TABLE audit.AuditEvent
(
    AuditEventId bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AuditEvent PRIMARY KEY,
    EventUid uniqueidentifier NOT NULL CONSTRAINT DF_AuditEvent_Uid DEFAULT (NEWSEQUENTIALID()),
    ActorUid uniqueidentifier NOT NULL,
    ActionCode varchar(80) NOT NULL,
    EntityType varchar(80) NOT NULL,
    EntityUid uniqueidentifier NULL,
    OccurredAtUtc datetime2(3) NOT NULL CONSTRAINT DF_AuditEvent_Occurred DEFAULT (SYSUTCDATETIME()),
    CorrelationUid uniqueidentifier NULL,
    OutcomeCode varchar(30) NOT NULL,
    Reason nvarchar(1000) NULL,
    CONSTRAINT UQ_AuditEvent_Uid UNIQUE (EventUid)
);
GO
CREATE INDEX IX_AuditEvent_Entity_Date ON audit.AuditEvent(EntityType, EntityUid, OccurredAtUtc DESC);
CREATE INDEX IX_AuditEvent_Actor_Date ON audit.AuditEvent(ActorUid, OccurredAtUtc DESC);
GO

INSERT INTO cat.ComponentType(ComponentCode, DisplayName) VALUES
('ERITROCITOS', N'Concentrado eritrocitario'),
('PLASMA_FRESCO_CONGELADO', N'Plasma fresco congelado'),
('PLAQUETAS', N'Concentrado plaquetario'),
('CRIOPRECIPITADO', N'Crioprecipitado');
GO
INSERT INTO cat.HospitalModule(ModuleCode, DisplayName) VALUES
('URGENCIAS', N'Urgencias'),
('QUIROFANO', N'Quirófano'),
('PISO_HOSPITALARIO', N'Piso Hospitalario'),
('BS', N'Banco de Sangre');
GO

CREATE ROLE BancoSangreApplicationRole AUTHORIZATION dbo;
GO
GRANT SELECT ON SCHEMA::cat TO BancoSangreApplicationRole;
GRANT SELECT, INSERT, UPDATE ON SCHEMA::don TO BancoSangreApplicationRole;
GRANT SELECT, INSERT, UPDATE ON SCHEMA::inv TO BancoSangreApplicationRole;
GRANT SELECT, INSERT, UPDATE ON SCHEMA::req TO BancoSangreApplicationRole;
GRANT SELECT, INSERT, UPDATE ON SCHEMA::wh TO BancoSangreApplicationRole;
GRANT SELECT, INSERT, UPDATE ON SCHEMA::intg TO BancoSangreApplicationRole;
GRANT INSERT ON SCHEMA::audit TO BancoSangreApplicationRole;
GO

/*
  Las políticas de conservación aprobadas por el hospital deben insertarse en
  cat.PreservationPolicy antes de registrar unidades. No se siembran intervalos
  clínicos aquí para evitar fijar una regla incompleta o desactualizada.
*/
