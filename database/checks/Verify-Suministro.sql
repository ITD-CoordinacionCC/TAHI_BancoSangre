SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_NAME() NOT LIKE N'BancoSangreFase4[_]%'
    THROW 51900, 'Esta verificación requiere una base temporal.', 1;
DECLARE @actor uniqueidentifier = NEWID(), @paciente uniqueidentifier = NEWID(), @origen uniqueidentifier = NEWID(),
    @unidad uniqueidentifier = NEWID(), @muestra uniqueidentifier = NEWID(), @solicitud uniqueidentifier,
    @comando uniqueidentifier = NEWID(), @ubicacion int, @politica int, @unidadId bigint, @revision bigint;
DECLARE @lista nvarchar(max) = CONCAT(N'["', @unidad, N'"]');
SELECT @revision = Revision FROM intg.InventoryRevision WHERE Id = 1;
INSERT inv.StorageLocation (LocationCode, DisplayName, LocationType) VALUES ('CHECK-SUM', N'Unidad de prueba', 'ROOM');
SET @ubicacion = CONVERT(int, SCOPE_IDENTITY());
INSERT cat.PreservationPolicy (ComponentCode, ProductVariantCode, PolicyVersion, MinimumCelsius,
    MaximumCelsius, EffectiveFromUtc, ApprovalReference)
VALUES ('ERITROCITOS','CHECK-SUM','V1',0,1,DATEADD(day,-1,SYSUTCDATETIME()),N'Datos ficticios');
SET @politica = CONVERT(int, SCOPE_IDENTITY());
INSERT inv.BloodUnit (UnitUid, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
    ABOGroup, RhD, BloodGroupVerifiedAtUtc, CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
VALUES (@unidad,'CHECK-SUM','ERITROCITOS','CHECK-SUM',@politica,'O','POS',SYSUTCDATETIME(),
    DATEADD(day,-1,SYSUTCDATETIME()),DATEADD(day,1,SYSUTCDATETIME()),'AVAILABLE',@ubicacion,@actor);
SET @unidadId = CONVERT(bigint, SCOPE_IDENTITY());
IF NOT EXISTS (SELECT 1 FROM inv.vw_AvailableBloodUnit WHERE UnitUid = @unidad)
    THROW 51901, 'Unidad liberada no visible.', 1;
EXEC req.RegisterSupplyRequest 'URGENCIAS', @origen, @paciente, NULL, 'ERITROCITOS', 1, 'NORMAL', NULL, 0x01, @actor;
SELECT @solicitud = RequestUid FROM req.HospitalRequest WHERE SourceRequestUid = @origen;
INSERT don.Sample (SampleUid, HospitalRequestId, SampleTypeCode, CollectedAtUtc, Status)
SELECT @muestra, HospitalRequestId, 'DEMO', SYSUTCDATETIME(), 'COLLECTED'
FROM req.HospitalRequest WHERE RequestUid = @solicitud;
EXEC req.ApplySupplyOperation 'CRUCE', @solicitud, @lista, @actor, @muestra, 1;
EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @lista, @actor;
EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @lista, @actor;
IF (SELECT COUNT(*) FROM req.UnitReservation WHERE BloodUnitId = @unidadId AND Status = 'ACTIVE') <> 1
    THROW 51902, 'La reserva repetida creó duplicados.', 1;
INSERT inv.UnitBlock (BloodUnitId, ReasonCode, Reason, BlockedAtUtc, BlockedByUid)
VALUES (@unidadId,'CHECK',N'Datos ficticios',SYSUTCDATETIME(),@actor);
BEGIN TRY
    EXEC req.ApplySupplyOperation 'ENTREGAR', @solicitud, @lista, @actor, @operacion = @comando;
    THROW 51903, 'Se intentó entregar una unidad bloqueada.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51204 THROW;
END CATCH;
IF EXISTS (SELECT 1 FROM req.Delivery WHERE SourceDeliveryUid = @comando)
    THROW 51904, 'El rechazo dejó una entrega parcial.', 1;
UPDATE inv.UnitBlock SET ReleasedAtUtc = SYSUTCDATETIME(), ReleasedByUid = @actor WHERE BloodUnitId = @unidadId;
UPDATE don.Sample SET Status = 'REJECTED' WHERE SampleUid = @muestra;
BEGIN TRY
    EXEC req.ApplySupplyOperation 'ENTREGAR', @solicitud, @lista, @actor, @operacion = @comando;
    THROW 51910, 'Se intentó entregar con una muestra rechazada.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51204 THROW;
END CATCH;
UPDATE don.Sample SET Status = 'COLLECTED' WHERE SampleUid = @muestra;
EXEC req.ApplySupplyOperation 'ENTREGAR', @solicitud, @lista, @actor, @operacion = @comando;
EXEC req.ApplySupplyOperation 'ENTREGAR', @solicitud, @lista, @actor, @operacion = @comando;
IF (SELECT COUNT(*) FROM req.Delivery WHERE SourceDeliveryUid = @comando) <> 1
    OR NOT EXISTS (SELECT 1 FROM req.vw_RequestBalance WHERE RequestUid = @solicitud AND Reserved = 0 AND Delivered = 1)
    THROW 51905, 'La entrega no conservó la idempotencia o el saldo.', 1;
IF (SELECT Revision FROM intg.InventoryRevision WHERE Id = 1) <= @revision
    THROW 51906, 'La revisión de inventario no cambió.', 1;
SELECT @revision = Revision FROM intg.InventoryRevision WHERE Id = 1;
BEGIN TRANSACTION;
UPDATE inv.BloodUnit SET Status = 'DISCARDED' WHERE BloodUnitId = @unidadId;
ROLLBACK TRANSACTION;
IF (SELECT Revision FROM intg.InventoryRevision WHERE Id = 1) <> @revision
    THROW 51907, 'Una operación revertida alteró la revisión.', 1;
SET @unidad = NEWID();
INSERT inv.BloodUnit (UnitUid, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
    CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
VALUES (@unidad,'CHECK-EXP','ERITROCITOS','CHECK-SUM',@politica,DATEADD(day,-2,SYSUTCDATETIME()),
    DATEADD(day,-1,SYSUTCDATETIME()),'PENDING_TESTS',@ubicacion,@actor);
EXEC inv.ExpireBloodUnits @actor;
EXEC inv.ExpireBloodUnits @actor;
IF NOT EXISTS (SELECT 1 FROM inv.BloodUnit WHERE UnitUid = @unidad AND Status = 'EXPIRED')
    OR (SELECT COUNT(*) FROM audit.AuditEvent WHERE EntityUid = @unidad AND ActionCode = 'UNIT_EXPIRED') <> 1
    THROW 51908, 'El proceso de caducidad no conservó la idempotencia.', 1;
INSERT inv.BloodUnit (UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId, ABOGroup, RhD,
    BloodGroupVerifiedAtUtc, CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
VALUES ('CHECK-RACE','ERITROCITOS','CHECK-SUM',@politica,'O','POS',SYSUTCDATETIME(),
    DATEADD(day,-1,SYSUTCDATETIME()),DATEADD(day,1,SYSUTCDATETIME()),'AVAILABLE',@ubicacion,@actor);
SET @unidadId = CONVERT(bigint, SCOPE_IDENTITY());
DECLARE @compiten table (Origen uniqueidentifier PRIMARY KEY);
INSERT @compiten VALUES (NEWID()), (NEWID());
INSERT req.HospitalRequest (SourceModuleCode, SourceRequestUid, PayloadHash, PatientUid, Priority, Status, RequestedByUid)
SELECT 'URGENCIAS', Origen, 0x01, NEWID(), 'NORMAL', 'RECEIVED', @actor FROM @compiten;
INSERT req.HospitalRequestLine (HospitalRequestId, ComponentCode, RequestedQuantity, LineStatus)
SELECT HospitalRequestId, 'ERITROCITOS', 1, 'PENDING'
FROM req.HospitalRequest r JOIN @compiten c ON c.Origen = r.SourceRequestUid;
INSERT don.Sample (HospitalRequestId, SampleTypeCode, CollectedAtUtc, Status)
SELECT r.HospitalRequestId, 'DEMO', SYSUTCDATETIME(), 'COLLECTED'
FROM req.HospitalRequest r JOIN @compiten c ON c.Origen = r.SourceRequestUid;
INSERT req.CompatibilityAssessment (HospitalRequestLineId, BloodUnitId, AssessmentType, Result,
    TestedAtUtc, PerformedByUid, ProtocolVersion, SampleId)
SELECT l.HospitalRequestLineId, @unidadId, 'CROSSMATCH', 'COMPATIBLE', SYSUTCDATETIME(), @actor, 'DEMO', m.SampleId
FROM req.HospitalRequestLine l JOIN req.HospitalRequest r ON r.HospitalRequestId = l.HospitalRequestId
JOIN @compiten c ON c.Origen = r.SourceRequestUid
JOIN don.Sample m ON m.HospitalRequestId = r.HospitalRequestId;
PRINT 'SQL: disponibilidad, reserva y entrega idempotentes, bloqueo, revisión transaccional y caducidad verificados.';
