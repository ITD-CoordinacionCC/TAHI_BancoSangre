SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_NAME() NOT LIKE N'BancoSangreFase4[_]%' THROW 51960,'Se requiere una base temporal.',1;

DECLARE @origen uniqueidentifier=NEWID(),@destino uniqueidentifier=NEWID(),@equipo uniqueidentifier=NEWID(),
    @unidad uniqueidentifier=NEWID(),@vencida uniqueidentifier=NEWID(),@actor uniqueidentifier=NEWID(),
    @op uniqueidentifier=NEWID(),@incidencia uniqueidentifier=NEWID(),@evento uniqueidentifier=NEWID(),
    @fecha datetime2(3)=DATEADD(second,-10,SYSUTCDATETIME()),@hasta datetime2(3)=DATEADD(day,2,SYSUTCDATETIME()),
    @idUnidad bigint,@idEquipo int,@idOrigen int,@idDestino int,@idPolitica int,@json nvarchar(max);
DECLARE @respuesta TABLE (Parte nvarchar(max));
INSERT inv.StorageLocation(LocationUid,LocationCode,DisplayName,LocationType) VALUES(@origen,'CHECK-CO-ORIGEN',N'Origen ficticio','REFRIGERATOR');
SET @idOrigen=SCOPE_IDENTITY();
INSERT inv.StorageLocation(LocationUid,LocationCode,DisplayName,LocationType) VALUES(@destino,'CHECK-CO-DESTINO',N'Destino ficticio','REFRIGERATOR');
SET @idDestino=SCOPE_IDENTITY();
INSERT inv.RefrigerationEquipment(EquipmentUid,EquipmentCode,DisplayName,EquipmentType,StorageLocationId,OperationalStatus)
VALUES(@equipo,'CHECK-CO',N'Equipo ficticio','REFRIGERATOR',@idDestino,'OPERATIONAL');
SET @idEquipo=SCOPE_IDENTITY();
INSERT cat.PreservationPolicy(ComponentCode,ProductVariantCode,PolicyVersion,MinimumCelsius,MaximumCelsius,EffectiveFromUtc,ApprovalReference)
VALUES('ERITROCITOS','CHECK-CO','V1',0,1,DATEADD(day,-2,@fecha),N'Valores ficticios para SQL');
SET @idPolitica=SCOPE_IDENTITY();
INSERT inv.BloodUnit(UnitUid,UnitNumber,ComponentCode,ProductVariantCode,PreservationPolicyId,ABOGroup,RhD,
    BloodGroupVerifiedAtUtc,CollectedAtUtc,ExpiresAtUtc,Status,CurrentLocationId,CreatedByUid)
VALUES(@unidad,'CHECK-CO-A','ERITROCITOS','CHECK-CO',@idPolitica,'O','POS',@fecha,DATEADD(day,-1,@fecha),DATEADD(day,1,@fecha),'AVAILABLE',@idOrigen,@actor);
SET @idUnidad=SCOPE_IDENTITY();
INSERT inv.BloodUnit(UnitUid,UnitNumber,ComponentCode,ProductVariantCode,PreservationPolicyId,
    CollectedAtUtc,ExpiresAtUtc,Status,CurrentLocationId,CreatedByUid)
VALUES(@vencida,'CHECK-CO-B','ERITROCITOS','CHECK-CO',@idPolitica,DATEADD(day,-2,@fecha),DATEADD(day,-1,@fecha),'EXPIRED',@idOrigen,@actor);

BEGIN TRY
    EXEC inv.TransferBloodUnit @unidad,@origen,@destino,@op,@actor,N'Ficha ficticia';
    THROW 51961,'El traslado debe rechazarse si falta una lectura.',1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER()<>51409 THROW;
END CATCH;
IF NOT EXISTS(SELECT 1 FROM inv.BloodUnit WHERE UnitUid=@unidad AND CurrentLocationId=@idOrigen)
    OR EXISTS(SELECT 1 FROM audit.OperationalReceipt WHERE OperationUid=@op)
    THROW 51962,'El rechazo debe conservar la ubicación y el UID de operación.',1;
EXEC inv.RecordTemperature @equipo,@evento,@fecha,0.5,'MANUAL';
EXEC inv.RecordTemperature @equipo,@evento,@fecha,0.5,'MANUAL';
IF (SELECT COUNT(*) FROM inv.TemperatureReading WHERE SourceEventUid=@evento)<>1 THROW 51963,'Lectura duplicada.',1;
BEGIN TRY
    EXEC inv.RecordTemperature @equipo,@evento,@fecha,0.8,'MANUAL';
    THROW 51964,'El evento debe rechazar otra lectura.',1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER()<>51409 THROW;
END CATCH;
EXEC inv.TransferBloodUnit @unidad,@origen,@destino,@op,@actor,N'Ficha ficticia';
EXEC inv.TransferBloodUnit @unidad,@origen,@destino,@op,@actor,N'Ficha ficticia';
IF (SELECT COUNT(*) FROM inv.UnitMovement WHERE BloodUnitId=@idUnidad AND MovementType='TRANSFERRED')<>1
    OR NOT EXISTS(SELECT 1 FROM inv.BloodUnit WHERE UnitUid=@unidad AND CurrentLocationId=@idDestino)
    THROW 51965,'El traslado no quedó registrado una vez.',1;
INSERT @respuesta EXEC inv.ReadEquipmentTemperature @equipo;
SELECT @json=STRING_AGG(Parte,'') FROM @respuesta;
IF ISNULL(JSON_VALUE(@json,'$.enRango'),'')<>'true' OR JSON_VALUE(@json,'$.lectura.origen')<>'MANUAL'
    THROW 51966,'La consulta de temperatura no devolvió rango y origen.',1;
DELETE @respuesta;
INSERT inv.EquipmentMaintenance(EquipmentId,MaintenanceType,ScheduledAtUtc,ResultCode,RecordedByUid)
VALUES(@idEquipo,'CALIBRATION',@hasta,'SCHEDULED',@actor);
INSERT @respuesta EXEC inv.ReadRefrigerationEquipment @equipo;
SELECT @json=STRING_AGG(Parte,'') FROM @respuesta;
IF ISNULL(JSON_VALUE(@json,'$.mantenimientos[0].tipo'),'')<>'CALIBRATION' THROW 51967,'Falta el mantenimiento.',1;

DELETE @respuesta;
SET @op=NEWID();
INSERT @respuesta EXEC inv.ReconcileBloodInventory @destino,@op,@actor,N'[]',N'Conteo ficticio';
SELECT @json=STRING_AGG(Parte,'') FROM @respuesta;
IF ISNULL(TRY_CONVERT(uniqueidentifier,JSON_VALUE(@json,'$.faltantes[0]')),'00000000-0000-0000-0000-000000000000')<>@unidad
    THROW 51968,'La conciliación omitió la unidad faltante.',1;

DELETE @respuesta;
INSERT @respuesta EXEC inv.ListExpiryAlerts @fecha,@hasta;
SELECT @json=STRING_AGG(Parte,'') FROM @respuesta;
IF NOT EXISTS(SELECT 1 FROM OPENJSON(@json) WITH(uid uniqueidentifier '$.unidadUid',estado varchar(30) '$.estado')
    WHERE uid=@vencida AND estado='VENCIDA') OR NOT EXISTS(
    SELECT 1 FROM OPENJSON(@json) WITH(uid uniqueidentifier '$.unidadUid',estado varchar(30) '$.estado')
    WHERE uid=@unidad AND estado='PROXIMA_A_VENCER') THROW 51969,'Clasificación de caducidad incorrecta.',1;
SET @op=NEWID();
EXEC inv.DiscardBloodUnit @vencida,@op,@actor,N'Vencida',N'Disposición ficticia';
IF NOT EXISTS(SELECT 1 FROM inv.BloodUnit WHERE UnitUid=@vencida AND Status='DISCARDED')
    THROW 51970,'La baja no quedó registrada.',1;

INSERT inv.ConservationIncident(IncidentUid,EquipmentId,IncidentType,StartedAtUtc,Description,RecordedByUid)
VALUES(@incidencia,@idEquipo,'POWER_FAILURE',@fecha,N'Corte ficticio',@actor);
DECLARE @idIncidencia bigint=SCOPE_IDENTITY();
INSERT inv.ConservationIncidentUnit(ConservationIncidentId,BloodUnitId,AssessmentStatus) VALUES(@idIncidencia,@idUnidad,'PENDING');
INSERT inv.UnitBlock(BloodUnitId,ConservationIncidentId,ReasonCode,Reason,BlockedAtUtc,BlockedByUid)
VALUES(@idUnidad,@idIncidencia,'CHECK-CO',N'Bloqueo por incidencia',@fecha,@actor),
    (@idUnidad,NULL,'CHECK-CO-OTRO',N'Bloqueo independiente',@fecha,@actor);
SET @op=NEWID();
EXEC inv.ConfirmBackupPower @incidencia,@op,@actor,'ACTIVE',1,N'Respaldo observado';
IF NOT EXISTS(SELECT 1 FROM inv.RefrigerationEquipment WHERE EquipmentUid=@equipo AND BackupPowerStatus='ACTIVE')
    OR NOT EXISTS(SELECT 1 FROM inv.ConservationIncidentUnit WHERE ConservationIncidentId=@idIncidencia AND AssessmentStatus='PENDING')
    THROW 51971,'Confirmar el respaldo no debe resolver unidades.',1;
SET @op=NEWID();
EXEC inv.ResolveConservationUnit @incidencia,@unidad,@op,@actor,'LEVANTAR_BLOQUEO',N'Evaluación ficticia aprobada';
IF NOT EXISTS(SELECT 1 FROM inv.UnitBlock WHERE BloodUnitId=@idUnidad AND ConservationIncidentId=@idIncidencia AND ReleasedAtUtc IS NOT NULL)
    OR NOT EXISTS(SELECT 1 FROM inv.UnitBlock WHERE BloodUnitId=@idUnidad AND ConservationIncidentId IS NULL AND ReleasedAtUtc IS NULL)
    THROW 51972,'La disposición debe retirar únicamente el bloqueo de esa incidencia.',1;
DELETE @respuesta;
INSERT @respuesta EXEC inv.TraceBloodUnit @unidad;
SELECT @json=STRING_AGG(Parte,'') FROM @respuesta;
IF ISNULL(JSON_VALUE(@json,'$.movimientos[0].tipo'),'')<>'TRANSFERRED' THROW 51973,'Falta el traslado en trazabilidad.',1;

DECLARE @externa uniqueidentifier=NEWID(),@paciente uniqueidentifier=NEWID(),@solicitud uniqueidentifier,@triage uniqueidentifier=NEWID();
EXEC req.RegisterSupplyRequest 'QUIROFANO',@externa,@paciente,NULL,'ERITROCITOS',2,'NORMAL',NULL,0x01,@actor;
SELECT @solicitud=RequestUid FROM req.HospitalRequest WHERE SourceRequestUid=@externa;
SET @op=NEWID();
BEGIN TRY
    EXEC req.EditSupplyRequest @solicitud,'URGENCIAS',@op,@actor,4,'NORMAL',N'Ajena';
    THROW 51974,'Otro módulo pudo editar el folio.',1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER()<>51404 THROW;
END CATCH;
EXEC req.ReviewSupplyRequest @solicitud,@op,@actor,'PEDIR_CORRECCION','URGENTE',@triage,N'Revisión ficticia';
IF NOT EXISTS(SELECT 1 FROM req.HospitalRequest WHERE RequestUid=@solicitud AND TriageUid=@triage AND Status='CORRECTION_REQUIRED')
    THROW 51975,'Falta la corrección con Triage.',1;
SET @op=NEWID();
EXEC req.EditSupplyRequest @solicitud,'QUIROFANO',@op,@actor,4,'URGENTE',N'Cantidad corregida';
IF NOT EXISTS(SELECT 1 FROM req.HospitalRequest r JOIN req.HospitalRequestLine l ON r.HospitalRequestId=l.HospitalRequestId
    WHERE r.RequestUid=@solicitud AND r.Status='UNDER_REVIEW' AND l.RequestedQuantity=4)
    THROW 51976,'La corrección no retornó a revisión con la cantidad actualizada.',1;
SET @op=NEWID();
EXEC req.ReviewSupplyRequest @solicitud,@op,@actor,'RECHAZAR','URGENTE',NULL,N'Rechazo ficticio';
BEGIN TRY
    SET @op=NEWID();
    EXEC req.EditSupplyRequest @solicitud,'QUIROFANO',@op,@actor,5,'NORMAL',N'No permitido';
    THROW 51977,'Pudo modificarse una solicitud rechazada.',1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER()<>51409 THROW;
END CATCH;
PRINT 'Verificado: traslados, temperatura, baja, conciliación, alertas, trazabilidad, conservación, respaldo y revisión de solicitudes.';
