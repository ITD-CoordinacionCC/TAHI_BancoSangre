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
EXEC req.RegisterSupplyRequest 'URGENCIAS', @origen, @paciente, NULL, 'ERITROCITOS', 2, 'URGENTE', NULL, 0x01, @actor;
SELECT @solicitud = RequestUid FROM req.HospitalRequest WHERE SourceRequestUid = @origen;
INSERT don.Sample (SampleUid, HospitalRequestId, SampleTypeCode, CollectedAtUtc, Status)
SELECT @muestra, HospitalRequestId, 'DEMO', SYSUTCDATETIME(), 'COLLECTED'
FROM req.HospitalRequest WHERE RequestUid = @solicitud;
BEGIN TRY
    EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @lista, @actor;
    THROW 51923, 'La urgencia no debe permitir reservar sin cruce compatible.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51204 THROW;
END CATCH;
BEGIN TRY
    EXEC req.ApplySupplyOperation 'ENTREGAR', @solicitud, @lista, @actor, @operacion = @comando;
    THROW 51928, 'La urgencia no debe despacharse con cruce pendiente.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51204 THROW;
END CATCH;
IF EXISTS (SELECT 1 FROM req.Delivery WHERE SourceDeliveryUid = @comando)
    OR NOT EXISTS (SELECT 1 FROM req.vw_RequestBalance WHERE RequestUid = @solicitud AND Delivered = 0 AND Reserved = 0)
    THROW 51929, 'El rechazo del despacho debe conservar el saldo.', 1;
EXEC req.ApplySupplyOperation 'CRUCE', @solicitud, @lista, @actor, @muestra, 1;
BEGIN TRY
    EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @lista, @actor, @protocolo = 'PRUEBA-V1';
    THROW 51951, 'El cruce de demostración no puede respaldar una reserva con protocolo configurado.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51204 THROW;
END CATCH;
EXEC req.ApplySupplyOperation 'CRUCE', @solicitud, @lista, @actor, @muestra, 1, @protocolo = 'PRUEBA-V1';
EXEC req.ApplySupplyOperation 'CRUCE', @solicitud, @lista, @actor, @muestra, 0, @protocolo = 'PRUEBA-V2';
BEGIN TRY
    EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @lista, @actor, @protocolo = 'PRUEBA-V1';
    THROW 51952, 'Un cruce compatible anterior no sustituye el resultado incompatible más reciente.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51204 THROW;
END CATCH;
EXEC req.ApplySupplyOperation 'CRUCE', @solicitud, @lista, @actor, @muestra, 1, @protocolo = 'PRUEBA-V1';
EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @lista, @actor, @protocolo = 'PRUEBA-V1';
EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @lista, @actor, @protocolo = 'PRUEBA-V1';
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
EXEC req.ApplySupplyOperation 'ENTREGAR', @solicitud, @lista, @actor, @operacion = @comando, @protocolo = 'PRUEBA-V1';
EXEC req.ApplySupplyOperation 'ENTREGAR', @solicitud, @lista, @actor, @operacion = @comando;
IF (SELECT COUNT(*) FROM req.Delivery WHERE SourceDeliveryUid = @comando) <> 1
    OR NOT EXISTS (SELECT 1 FROM req.vw_RequestBalance WHERE RequestUid = @solicitud AND Reserved = 0 AND Delivered = 1)
    THROW 51905, 'La entrega no conservó la idempotencia o el saldo.', 1;
DECLARE @unidadCancelacion uniqueidentifier = NEWID(), @cancelacion uniqueidentifier = NEWID();
INSERT inv.BloodUnit (UnitUid, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
    ABOGroup, RhD, BloodGroupVerifiedAtUtc, CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
VALUES (@unidadCancelacion,'CHECK-CANCEL','ERITROCITOS','CHECK-SUM',@politica,'O','POS',SYSUTCDATETIME(),
    DATEADD(day,-1,SYSUTCDATETIME()),DATEADD(day,1,SYSUTCDATETIME()),'AVAILABLE',@ubicacion,@actor);
DECLARE @listaCancelacion nvarchar(max) = CONCAT(N'["', @unidadCancelacion, N'"]');
EXEC req.ApplySupplyOperation 'CRUCE', @solicitud, @listaCancelacion, @actor, @muestra, 1;
EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @listaCancelacion, @actor;
EXEC req.CancelSupplyRequest 'URGENCIAS', @solicitud, @cancelacion, N'Prueba parcial', @actor;
EXEC req.CancelSupplyRequest 'URGENCIAS', @solicitud, @cancelacion, N'Prueba parcial', @actor;
IF NOT EXISTS (SELECT 1 FROM req.vw_RequestBalance WHERE RequestUid = @solicitud AND Status = 'CANCELLED' AND Delivered = 1 AND Reserved = 0)
    OR NOT EXISTS (SELECT 1 FROM inv.vw_AvailableBloodUnit WHERE UnitUid = @unidadCancelacion)
    OR (SELECT COUNT(*) FROM req.RequestCancellation c JOIN req.HospitalRequest r ON r.HospitalRequestId = c.HospitalRequestId
        WHERE r.RequestUid = @solicitud) <> 1
    OR NOT EXISTS (SELECT 1 FROM req.RequestCancellationLine cl JOIN req.RequestCancellation c ON c.RequestCancellationId = cl.RequestCancellationId
        WHERE c.SourceCancellationUid = @cancelacion AND cl.CancelledQuantity = 1)
    THROW 51920, 'La cancelación parcial no conservó la entrega o no liberó la reserva.', 1;
BEGIN TRY
    EXEC req.CancelSupplyRequest 'URGENCIAS', @solicitud, @cancelacion, N'Motivo diferente', @actor;
    THROW 51921, 'El mismo UID con datos diferentes debió causar conflicto.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51203 THROW;
END CATCH;
BEGIN TRY
    EXEC req.ApplySupplyOperation 'RESERVAR', @solicitud, @listaCancelacion, @actor;
    THROW 51922, 'Una solicitud cancelada no debe permitir nuevas reservas.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51203 THROW;
END CATCH;
UPDATE inv.BloodUnit SET Status = 'DISCARDED' WHERE UnitUid = @unidadCancelacion;
DECLARE @entrega uniqueidentifier = (SELECT DeliveryUid FROM req.Delivery WHERE SourceDeliveryUid = @comando),
    @origenDevolucion uniqueidentifier = NEWID(), @uidDevolucion uniqueidentifier, @recepcion uniqueidentifier = NEWID();
DECLARE @acuseOperacion uniqueidentifier = NEWID();
BEGIN TRY
    EXEC req.RecordDeliveryReceipt 'QUIROFANO', @entrega, @unidad, @acuseOperacion, 'RECEIVED', NULL, @actor;
    THROW 51951, 'Un módulo ajeno no debe confirmar la recepción.', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() <> 51251 THROW;
END CATCH;
DECLARE @acuses table (Uid uniqueidentifier, Creada bit);
INSERT @acuses EXEC req.RecordDeliveryReceipt 'URGENCIAS', @entrega, @unidad, @acuseOperacion, 'RECEIVED', NULL, @actor;
INSERT @acuses EXEC req.RecordDeliveryReceipt 'URGENCIAS', @entrega, @unidad, @acuseOperacion, 'RECEIVED', NULL, @actor;
IF (SELECT COUNT(*) FROM @acuses WHERE Creada=1) <> 1 OR (SELECT COUNT(DISTINCT Uid) FROM @acuses) <> 1
    OR (SELECT COUNT(*) FROM req.Receipt WHERE SourceReceiptUid=@acuseOperacion) <> 1
    OR NOT EXISTS (SELECT 1 FROM req.Delivery WHERE DeliveryUid=@entrega AND Status='RECEIVED')
    THROW 51952, 'El acuse debe ser idempotente y confirmar la entrega completa.', 1;
BEGIN TRY
    EXEC req.RecordDeliveryReceipt 'URGENCIAS', @entrega, @unidad, @acuseOperacion, 'DAMAGED', N'Prueba', @actor;
    THROW 51953, 'El reintento con datos distintos debe rechazarse.', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() <> 51252 THROW;
END CATCH;
DECLARE @operacionNueva uniqueidentifier=NEWID();
BEGIN TRY
    EXEC req.RecordDeliveryReceipt 'URGENCIAS', @entrega, @unidad, @operacionNueva, 'RECEIVED', NULL, @actor;
    THROW 51954, 'Otro UID no debe sobrescribir la recepción de una unidad.', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() <> 51252 THROW;
END CATCH;
PRINT 'Verificado: recepción del módulo dueño, acuse único y rechazo de datos distintos.';
DECLARE @origenDestinoInvalido uniqueidentifier = NEWID(), @hashDestino binary(32) = 0x01;
DECLARE @fechaDestinoInvalida datetime2(3) = DATEADD(day,-1,SYSUTCDATETIME());
BEGIN TRY
    EXEC req.ReportUnitTransfusion 'URGENCIAS', @entrega, @unidad, @origenDestinoInvalido,
        @fechaDestinoInvalida, @actor, @hashDestino;
    THROW 51957, 'No se debe admitir un destino anterior a la entrega.', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() <> 51243 THROW;
END CATCH;
SET @fechaDestinoInvalida = DATEADD(day,1,SYSUTCDATETIME());
BEGIN TRY
    EXEC req.ReportUnitTransfusion 'URGENCIAS', @entrega, @unidad, @origenDestinoInvalido,
        @fechaDestinoInvalida, @actor, @hashDestino;
    THROW 51958, 'No se debe admitir un destino futuro.', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() <> 51243 THROW;
END CATCH;
IF EXISTS (SELECT 1 FROM req.UnitOutcome WHERE SourceOutcomeUid=@origenDestinoInvalido)
    THROW 51959, 'La validación de fecha dejó un destino persistido.', 1;
PRINT 'Verificado: fechas de destino anteriores y futuras rechazadas sin guardar datos.';
DECLARE @nuevaEntrega uniqueidentifier=NEWID(), @lote uniqueidentifier=NEWID(), @presente uniqueidentifier=NEWID(),
    @ausente uniqueidentifier=NEWID(), @externa uniqueidentifier=NEWID(), @loteId bigint, @lineaRecepcion bigint;
SELECT @lineaRecepcion=du.HospitalRequestLineId FROM req.DeliveryUnit du
JOIN inv.BloodUnit u ON u.BloodUnitId=du.BloodUnitId WHERE u.UnitUid=@unidad;
INSERT inv.BloodUnit(UnitUid,UnitNumber,ComponentCode,ProductVariantCode,PreservationPolicyId,
    CollectedAtUtc,ExpiresAtUtc,Status,CurrentLocationId,CreatedByUid)
VALUES (@presente,'CHECK-RECEIPT-1','ERITROCITOS','CHECK-SUM',@politica,DATEADD(day,-1,SYSUTCDATETIME()),
    DATEADD(day,1,SYSUTCDATETIME()),'DELIVERED',@ubicacion,@actor),
       (@ausente,'CHECK-RECEIPT-2','ERITROCITOS','CHECK-SUM',@politica,DATEADD(day,-1,SYSUTCDATETIME()),
    DATEADD(day,1,SYSUTCDATETIME()),'DELIVERED',@ubicacion,@actor);
INSERT req.Delivery(DeliveryUid,SourceDeliveryUid,HospitalRequestId,DeliveredAtUtc,DeliveredByUid,Status)
SELECT @nuevaEntrega,NEWID(),HospitalRequestId,SYSUTCDATETIME(),@actor,'ISSUED'
FROM req.HospitalRequestLine WHERE HospitalRequestLineId=@lineaRecepcion;
SET @loteId=SCOPE_IDENTITY();
INSERT req.UnitReservation(HospitalRequestLineId,BloodUnitId,Status,ReservedAtUtc,ReleasedAtUtc,ReservedByUid,ReleasedByUid)
SELECT @lineaRecepcion,BloodUnitId,'CONSUMED',SYSUTCDATETIME(),SYSUTCDATETIME(),@actor,@actor
FROM inv.BloodUnit WHERE UnitUid IN (@presente,@ausente);
INSERT req.DeliveryUnit(DeliveryId,HospitalRequestLineId,BloodUnitId,UnitReservationId)
SELECT @loteId,@lineaRecepcion,u.BloodUnitId,r.UnitReservationId FROM inv.BloodUnit u
JOIN req.UnitReservation r ON r.BloodUnitId=u.BloodUnitId WHERE u.UnitUid IN (@presente,@ausente);
DECLARE @recibidas nvarchar(max)=CONCAT(N'["',@presente,N'"]'), @ajenas nvarchar(max)=CONCAT(N'["',@externa,N'"]');
BEGIN TRY
    EXEC req.RecordDeliveryReceiptBatch 'URGENCIAS', @nuevaEntrega, @lote, @ajenas, N'Prueba', @actor, 0x01;
    THROW 51960, 'Se admitió una unidad ajena al lote.', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() <> 51251 THROW;
END CATCH;
BEGIN TRY
    EXEC req.RecordDeliveryReceiptBatch 'URGENCIAS', @nuevaEntrega, @lote, @recibidas, NULL, @actor, 0x01;
    THROW 51961, 'Se admitió una discrepancia sin observación.', 1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() <> 51250 THROW;
END CATCH;
IF EXISTS (SELECT 1 FROM req.DeliveryReceipt WHERE DeliveryId=@loteId)
    THROW 51962, 'El rechazo dejó un acuse parcial.', 1;
DECLARE @acuseLote table (Uid uniqueidentifier, Creada bit);
CREATE USER ReceptorPrueba WITHOUT LOGIN;
ALTER ROLE BancoSangreApplicationRole ADD MEMBER ReceptorPrueba;
EXECUTE AS USER='ReceptorPrueba';
INSERT @acuseLote EXEC req.RecordDeliveryReceiptBatch 'URGENCIAS', @nuevaEntrega, @lote, @recibidas, N'Falta una unidad', @actor, 0x01;
INSERT @acuseLote EXEC req.RecordDeliveryReceiptBatch 'URGENCIAS', @nuevaEntrega, @lote, @recibidas, N'Falta una unidad', @actor, 0x01;
REVERT;
IF (SELECT COUNT(*) FROM @acuseLote WHERE Creada=1)<>1 OR (SELECT COUNT(DISTINCT Uid) FROM @acuseLote)<>1
   OR (SELECT COUNT(*) FROM req.Receipt r JOIN req.DeliveryUnit du ON du.DeliveryUnitId=r.DeliveryUnitId
       JOIN inv.BloodUnit u ON u.BloodUnitId=du.BloodUnitId
       WHERE du.DeliveryId=@loteId AND ((u.UnitUid=@presente AND ResultCode='RECEIVED')
           OR (u.UnitUid=@ausente AND ResultCode='MISSING')))<>2
   OR NOT EXISTS (SELECT 1 FROM req.Delivery WHERE DeliveryId=@loteId AND Status='PARTIAL_RECEIPT')
   OR NOT EXISTS (SELECT 1 FROM req.DeliveryReceipt WHERE DeliveryId=@loteId AND RecordedByUid=@actor)
    THROW 51963, 'La recepción por entrega no conservó el lote y su discrepancia.', 1;
PRINT 'Verificado: acuse único por entrega, recepción parcial, identidad del servicio y escritura mediante el procedimiento.';
EXEC req.RequestUnitReturn 'URGENCIAS', @entrega, @unidad, @origenDevolucion, N'Prueba de devolución';
SELECT @uidDevolucion = ReturnRequestUid FROM req.ReturnRequest WHERE SourceReturnUid = @origenDevolucion;
EXEC req.RequestUnitReturn 'URGENCIAS', @entrega, @unidad, @origenDevolucion, N'Prueba de devolución';
-- Simula un estado de inventario incorrecto para verificar la exclusión adicional de devoluciones abiertas.
UPDATE inv.BloodUnit SET Status = 'AVAILABLE' WHERE UnitUid = @unidad;
IF (SELECT COUNT(*) FROM req.ReturnRequest WHERE SourceReturnUid = @origenDevolucion) <> 1
    OR EXISTS (SELECT 1 FROM inv.vw_AvailableBloodUnit WHERE UnitUid = @unidad)
    THROW 51924, 'La solicitud de devolución duplicó o dejó disponible la unidad.', 1;
EXEC req.ReceiveUnitReturn @uidDevolucion, @recepcion, N'Condición ficticia', @actor;
EXEC req.ReceiveUnitReturn @uidDevolucion, @recepcion, N'Condición ficticia', @actor;
IF NOT EXISTS (SELECT 1 FROM req.ReturnRequest WHERE ReturnRequestUid = @uidDevolucion AND Status = 'RECEIVED_FOR_REVIEW'
    AND ReceivedByUid = @actor AND ObservedCondition = N'Condición ficticia')
    OR EXISTS (SELECT 1 FROM inv.vw_AvailableBloodUnit WHERE UnitUid = @unidad)
    THROW 51925, 'La recepción debe conservar la unidad fuera de disponibilidad.', 1;
UPDATE inv.BloodUnit SET Status = 'DELIVERED' WHERE UnitUid = @unidad;
INSERT req.UnitOutcome (DeliveryUnitId, SourceOutcomeUid, OutcomeCode, ReportedAtUtc, ReportedByUid)
SELECT DeliveryUnitId, NEWID(), 'TRANSFUSED', SYSUTCDATETIME(), @actor FROM req.DeliveryUnit WHERE BloodUnitId = @unidadId;
BEGIN TRY
    DECLARE @otraOperacion uniqueidentifier = NEWID();
    EXEC req.RequestUnitReturn 'URGENCIAS', @entrega, @unidad, @otraOperacion, N'Prueba';
    THROW 51926, 'No se debe devolver una unidad transfundida.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51232 THROW;
END CATCH;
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

DECLARE @origenUrgente uniqueidentifier = NEWID(), @solUrgente uniqueidentifier, @liberacion uniqueidentifier = NEWID(),
    @operadorUrgente uniqueidentifier = NEWID(), @uidRetorno uniqueidentifier, @entregaUrgente uniqueidentifier,
    @origenRetorno uniqueidentifier = NEWID(), @recepcionUrgente uniqueidentifier = NEWID(),
    @resolucionUrgente uniqueidentifier = NEWID(), @muestraUrgente uniqueidentifier = NEWID();
DECLARE @unidadUrgente uniqueidentifier = NEWID();
DECLARE @listaUrgente nvarchar(max) = CONCAT(N'["', @unidadUrgente, N'"]');
INSERT inv.BloodUnit (UnitUid, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
    ABOGroup, RhD, BloodGroupVerifiedAtUtc, CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
VALUES (@unidadUrgente,'CHECK-URG','ERITROCITOS','CHECK-SUM',@politica,'O','POS',SYSUTCDATETIME(),
    DATEADD(day,-1,SYSUTCDATETIME()),DATEADD(day,1,SYSUTCDATETIME()),'AVAILABLE',@ubicacion,@actor);
EXEC req.RegisterSupplyRequest 'URGENCIAS', @origenUrgente, @paciente, NULL, 'ERITROCITOS', 1, 'URGENTE', NULL, 0x02, @actor;
SELECT @solUrgente = RequestUid FROM req.HospitalRequest WHERE SourceRequestUid = @origenUrgente;
EXEC req.RequestEarlyRelease @liberacion, @solUrgente, @actor, N'Prueba de urgencia', @listaUrgente, 'PRUEBA-URG';
BEGIN TRY
    EXEC req.IssueEarlyRelease @liberacion, @actor, 'PRUEBA-URG';
    THROW 51953, 'El mismo actor solicitó y autorizó la liberación.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51262 THROW;
END CATCH;
BEGIN TRY
    EXEC req.IssueEarlyReleaseDemo @liberacion, @operadorUrgente;
    THROW 51954, 'La demostración autorizó una solicitud con otro protocolo.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51262 THROW;
END CATCH;
EXEC req.IssueEarlyRelease @liberacion, @operadorUrgente, 'PRUEBA-URG';
EXEC req.IssueEarlyRelease @liberacion, @operadorUrgente, 'PRUEBA-URG';
SELECT @entregaUrgente = d.DeliveryUid FROM req.EarlyReleaseRequest r JOIN req.Delivery d ON d.DeliveryId = r.DeliveryId
WHERE r.RequestUid = @liberacion;
EXEC req.RequestUnitReturn 'URGENCIAS', @entregaUrgente, @unidadUrgente, @origenRetorno, N'Retorno de prueba';
SELECT @uidRetorno = ReturnRequestUid FROM req.ReturnRequest WHERE SourceReturnUid = @origenRetorno;
EXEC req.ReceiveUnitReturn @uidRetorno, @recepcionUrgente, N'Condición de prueba', @operadorUrgente;
BEGIN TRY
    EXEC req.ResolveUnitReturn @uidRetorno, @resolucionUrgente, @actor, 'REINCORPORAR', N'Prueba', N'Evidencia', 'PRUEBA-DEV';
    THROW 51955, 'La devolución reincorporó una unidad con cruce pendiente.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51232 THROW;
END CATCH;
INSERT don.Sample (SampleUid, HospitalRequestId, SampleTypeCode, CollectedAtUtc, Status)
SELECT @muestraUrgente, HospitalRequestId, 'PRUEBA', SYSUTCDATETIME(), 'COLLECTED' FROM req.HospitalRequest WHERE RequestUid = @solUrgente;
EXEC req.ApplySupplyOperation 'CRUCE', @solUrgente, @listaUrgente, @actor, @muestraUrgente, 0, @protocolo = 'PRUEBA-V1';
EXEC req.ApplySupplyOperation 'CRUCE', @solUrgente, @listaUrgente, @actor, @muestraUrgente, 0, @protocolo = 'PRUEBA-V1';
IF NOT EXISTS (SELECT 1 FROM req.EarlyReleaseRequest r JOIN req.EmergencyReleaseUnit u ON u.EmergencyReleaseId = r.EmergencyReleaseId
    WHERE r.RequestUid = @liberacion AND u.CompatibilityPending = 0)
    THROW 51956, 'El cruce posterior no cerró el pendiente.', 1;
EXEC req.ResolveUnitReturn @uidRetorno, @resolucionUrgente, @actor, 'BAJA', N'Terminar prueba', NULL, 'PRUEBA-DEV';
EXEC req.ResolveUnitReturn @uidRetorno, @resolucionUrgente, @actor, 'BAJA', N'Terminar prueba', NULL, 'PRUEBA-DEV';
IF NOT EXISTS (SELECT 1 FROM req.ReturnRequest WHERE ReturnRequestUid = @uidRetorno AND Status = 'DISPOSED'
    AND ResolutionProtocolVersion = 'PRUEBA-DEV' AND ResolvedByUid = @actor)
    THROW 51957, 'La resolución no conservó el protocolo y el actor.', 1;
PRINT 'SQL: liberación con dos actores, cruce posterior y resolución de devolución verificados.';

DECLARE @unidadRevision uniqueidentifier = NEWID(), @revisionLiberacion uniqueidentifier = NEWID(), @idUnidadRevision bigint,
    @idMuestraRevision bigint, @pruebaGrupo smallint, @pruebaFactor smallint, @grupoUid uniqueidentifier = NEWID(),
    @factorUid uniqueidentifier = NEWID(), @vigenciaRevision datetime2(3) = DATEADD(hour,1,SYSUTCDATETIME());
INSERT inv.BloodUnit (UnitUid, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId, CollectedAtUtc,
    ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
VALUES (@unidadRevision,'CHECK-REV','ERITROCITOS','CHECK-SUM',@politica,DATEADD(day,-1,SYSUTCDATETIME()),
    DATEADD(day,1,SYSUTCDATETIME()),'PENDING_TESTS',@ubicacion,@actor);
SET @idUnidadRevision = SCOPE_IDENTITY();
INSERT don.Sample (BloodUnitId, SampleTypeCode, CollectedAtUtc, Status) VALUES (@idUnidadRevision,'PRUEBA',DATEADD(hour,-2,SYSUTCDATETIME()),'COMPLETED');
SET @idMuestraRevision = SCOPE_IDENTITY();
INSERT cat.LaboratoryTestType (TestCode, DisplayName) VALUES ('CHECK-ABO', N'Grupo de prueba');
SET @pruebaGrupo = SCOPE_IDENTITY();
INSERT cat.LaboratoryTestType (TestCode, DisplayName) VALUES ('CHECK-RH', N'Factor de prueba');
SET @pruebaFactor = SCOPE_IDENTITY();
INSERT don.LaboratoryResult (ResultUid, SampleId, LaboratoryTestTypeId, ResultCode, IsFinal, RecordedAtUtc, RecordedByUid)
VALUES (@grupoUid,@idMuestraRevision,@pruebaGrupo,'O',1,DATEADD(hour,-1,SYSUTCDATETIME()),@actor),
       (@factorUid,@idMuestraRevision,@pruebaFactor,'POS',1,DATEADD(hour,-1,SYSUTCDATETIME()),@actor);
BEGIN TRY
    EXEC inv.RecordReleaseReview @unidadRevision,@revisionLiberacion,@actor,@factorUid,@grupoUid,@vigenciaRevision,N'REF','CHECK-REV','CHECK-ABO','CHECK-RH';
    THROW 51958, 'Se aceptaron resultados de pruebas intercambiadas.', 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() <> 51124 THROW;
END CATCH;
CREATE USER RevisionPrueba WITHOUT LOGIN;
ALTER ROLE BancoSangreApplicationRole ADD MEMBER RevisionPrueba;
EXECUTE AS USER = 'RevisionPrueba';
EXEC inv.RecordReleaseReview @unidadRevision,@revisionLiberacion,@actor,@grupoUid,@factorUid,@vigenciaRevision,N'REF','CHECK-REV','CHECK-ABO','CHECK-RH';
EXEC inv.RecordReleaseReview @unidadRevision,@revisionLiberacion,@actor,@grupoUid,@factorUid,@vigenciaRevision,N'REF','CHECK-REV','CHECK-ABO','CHECK-RH';
REVERT;
IF NOT EXISTS (SELECT 1 FROM inv.UnitReleaseReview rr JOIN inv.BloodUnit u ON u.BloodUnitId=rr.BloodUnitId
    WHERE rr.ReviewUid=@revisionLiberacion AND rr.ApprovedUnitVersion=u.RowVersion AND u.Status='PENDING_TESTS'
      AND u.ABOGroup='O' AND u.RhD='POS' AND rr.ReviewProtocolVersion='CHECK-REV')
    THROW 51959, 'La revisión no conservó la versión o cambió indebidamente la disponibilidad.', 1;
PRINT 'SQL: revisión firmada con resultados finales e idempotencia verificada.';
