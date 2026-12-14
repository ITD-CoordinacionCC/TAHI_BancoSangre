USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE OR ALTER PROCEDURE inv.RecordTemperature
    @equipo uniqueidentifier, @evento uniqueidentifier, @fecha datetime2(3), @celsius decimal(6,2), @origen varchar(40)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @id int;
    BEGIN TRY
    BEGIN TRANSACTION;
    SELECT @id=EquipmentId FROM inv.RefrigerationEquipment WITH(UPDLOCK,HOLDLOCK) WHERE EquipmentUid=@equipo AND IsActive=1;
    IF @id IS NULL THROW 51404,'Equipo inexistente o inactivo.',1;
    IF @fecha>SYSUTCDATETIME() THROW 51409,'La lectura tiene fecha futura.',1;
    IF EXISTS(SELECT 1 FROM inv.TemperatureReading WHERE EquipmentId=@id AND SourceEventUid=@evento)
    BEGIN
        IF NOT EXISTS(SELECT 1 FROM inv.TemperatureReading WHERE EquipmentId=@id AND SourceEventUid=@evento
            AND MeasuredAtUtc=@fecha AND TemperatureCelsius=@celsius AND SourceCode=@origen)
            THROW 51409,'El evento de temperatura ya se usó con otros datos.',1;
    END
    ELSE
        INSERT inv.TemperatureReading(EquipmentId,MeasuredAtUtc,TemperatureCelsius,SourceCode,SourceEventUid)
        VALUES(@id,@fecha,@celsius,@origen,@evento);
    COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE inv.ReadEquipmentTemperature @equipo uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT EXISTS(SELECT 1 FROM inv.RefrigerationEquipment WHERE EquipmentUid=@equipo AND IsActive=1)
        THROW 51404,'Equipo inexistente o inactivo.',1;
    DECLARE @ahora datetime2(3)=SYSUTCDATETIME(),@resultado nvarchar(max);
    SET @resultado=(SELECT e.TemperatureFreshMinutes AS vigenciaMinutos,
        JSON_QUERY((SELECT TODATETIMEOFFSET(q.MeasuredAtUtc,'+00:00') AS medidaUtc,q.TemperatureCelsius AS celsius,q.SourceCode AS origen
            FROM inv.TemperatureReading q WHERE q.TemperatureReadingId=t.TemperatureReadingId
            FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)) AS lectura,
        CONVERT(bit,CASE WHEN t.TemperatureReadingId IS NOT NULL AND rangos.Cantidad>0
            THEN CASE WHEN t.TemperatureCelsius BETWEEN rangos.Minimo AND rangos.Maximo THEN 1 ELSE 0 END END) AS enRango
    FROM inv.RefrigerationEquipment e
    OUTER APPLY(SELECT TOP (1) t.TemperatureReadingId,t.MeasuredAtUtc,t.TemperatureCelsius,t.SourceCode
        FROM inv.TemperatureReading t WHERE t.EquipmentId=e.EquipmentId ORDER BY t.MeasuredAtUtc DESC,t.TemperatureReadingId DESC) t
    OUTER APPLY(SELECT COUNT_BIG(*) AS Cantidad,MAX(p.MinimumCelsius) AS Minimo,MIN(p.MaximumCelsius) AS Maximo
        FROM inv.BloodUnit u JOIN cat.PreservationPolicy p ON p.PreservationPolicyId=u.PreservationPolicyId
        WHERE u.CurrentLocationId=e.StorageLocationId AND u.Status IN ('PENDING_TESTS','AVAILABLE')
            AND p.EffectiveFromUtc<=@ahora AND (p.EffectiveToUtc IS NULL OR p.EffectiveToUtc>@ahora)) rangos
    WHERE e.EquipmentUid=@equipo FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    SELECT @resultado;
END;
GO
CREATE OR ALTER PROCEDURE inv.ReadRefrigerationEquipment @equipo uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT EXISTS(SELECT 1 FROM inv.RefrigerationEquipment WHERE EquipmentUid=@equipo)
        THROW 51404,'Equipo inexistente.',1;
    DECLARE @resultado nvarchar(max);
    SET @resultado=(SELECT e.EquipmentUid AS equipoUid,e.DisplayName AS nombre,
        CASE WHEN e.IsActive=0 THEN 'INACTIVO' ELSE e.OperationalStatus END AS estado,e.BackupPowerStatus AS respaldo,
        JSON_QUERY((SELECT TOP (100) m.MaintenanceType AS tipo,m.ResultCode AS resultado,
            TODATETIMEOFFSET(m.ScheduledAtUtc,'+00:00') AS programadoUtc,TODATETIMEOFFSET(m.PerformedAtUtc,'+00:00') AS realizadoUtc,m.Notes AS notas
            FROM inv.EquipmentMaintenance m WHERE m.EquipmentId=e.EquipmentId
            ORDER BY COALESCE(m.PerformedAtUtc,m.ScheduledAtUtc) DESC,m.EquipmentMaintenanceId DESC FOR JSON PATH)) AS mantenimientos
    FROM inv.RefrigerationEquipment e WHERE e.EquipmentUid=@equipo FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    SELECT @resultado;
END;
GO
CREATE OR ALTER PROCEDURE inv.ResolveConservationUnit
    @incidencia uniqueidentifier,@unidad uniqueidentifier,@op uniqueidentifier,@actor uniqueidentifier,
    @disposicion varchar(20),@evidencia nvarchar(500)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @repetido bit,@id bigint,@idUnidad bigint,@ubicacion int,@estado varchar(24),@vigente bit,
        @anterior varchar(24),@equipo int,@ahora datetime2(3)=SYSUTCDATETIME();
    DECLARE @datos nvarchar(max)=(SELECT @unidad AS unidad,@disposicion AS disposicion,@evidencia AS evidencia FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    BEGIN TRY
    BEGIN TRANSACTION;
    EXEC audit.RegisterOperationalReceipt @op,'RESOLVE_CONSERVATION_UNIT',@incidencia,@actor,@datos,@repetido OUTPUT;
    IF @repetido=0
    BEGIN
        SELECT @id=ConservationIncidentId,@equipo=EquipmentId FROM inv.ConservationIncident WITH(UPDLOCK,HOLDLOCK) WHERE IncidentUid=@incidencia;
        SELECT @idUnidad=BloodUnitId,@ubicacion=CurrentLocationId,@estado=Status,
            @vigente=CASE WHEN ExpiresAtUtc>@ahora THEN 1 ELSE 0 END
        FROM inv.BloodUnit WITH(UPDLOCK,HOLDLOCK) WHERE UnitUid=@unidad;
        SELECT @anterior=AssessmentStatus FROM inv.ConservationIncidentUnit WHERE ConservationIncidentId=@id AND BloodUnitId=@idUnidad;
        IF @anterior IS NULL THROW 51404,'La unidad no pertenece a la incidencia.',1;
        IF @anterior NOT IN ('PENDING','QUARANTINED') THROW 51409,'La unidad ya tiene una disposicion final.',1;
        IF @disposicion NOT IN ('MANTENER_BLOQUEO','LEVANTAR_BLOQUEO','BAJA') THROW 51409,'Disposicion invalida.',1;
        IF @disposicion IN ('LEVANTAR_BLOQUEO','BAJA') AND EXISTS(
            SELECT 1 FROM req.UnitReservation WHERE BloodUnitId=@idUnidad AND Status='ACTIVE')
            THROW 51409,'Libera la reserva activa antes de resolver la unidad.',1;
        IF @disposicion='LEVANTAR_BLOQUEO' AND (@estado NOT IN ('PENDING_TESTS','AVAILABLE') OR @vigente=0
            OR NOT EXISTS(SELECT 1 FROM inv.RefrigerationEquipment e JOIN inv.StorageLocation l ON l.StorageLocationId=e.StorageLocationId
                WHERE e.EquipmentId=@equipo AND e.IsActive=1 AND e.OperationalStatus='OPERATIONAL' AND l.IsActive=1 AND l.StorageLocationId=@ubicacion))
            THROW 51409,'La unidad o el equipo no están en condiciones para retirar el bloqueo.',1;
        IF @disposicion='LEVANTAR_BLOQUEO' AND NOT EXISTS (
            SELECT 1 FROM inv.RefrigerationEquipment e
            CROSS APPLY (SELECT TOP (1) t.TemperatureCelsius,t.MeasuredAtUtc
                FROM inv.TemperatureReading t WHERE t.EquipmentId=e.EquipmentId
                ORDER BY t.MeasuredAtUtc DESC,t.TemperatureReadingId DESC) lectura
            JOIN inv.BloodUnit u ON u.BloodUnitId=@idUnidad
            JOIN cat.PreservationPolicy p ON p.PreservationPolicyId=u.PreservationPolicyId
            WHERE e.EquipmentId=@equipo AND lectura.MeasuredAtUtc BETWEEN DATEADD(minute,-e.TemperatureFreshMinutes,@ahora) AND @ahora
                AND lectura.TemperatureCelsius BETWEEN p.MinimumCelsius AND p.MaximumCelsius
                AND p.EffectiveFromUtc<=@ahora AND (p.EffectiveToUtc IS NULL OR p.EffectiveToUtc>@ahora))
            THROW 51409,'No hay una lectura vigente dentro del rango aplicable.',1;
        IF @disposicion='BAJA' AND (@ubicacion IS NULL OR @estado NOT IN ('AVAILABLE','PENDING_TESTS','EXPIRED'))
            THROW 51409,'La unidad no admite una baja de inventario.',1;
        IF @disposicion='BAJA'
        BEGIN
            UPDATE inv.BloodUnit SET Status='DISCARDED' WHERE BloodUnitId=@idUnidad;
            INSERT inv.UnitMovement(BloodUnitId,FromLocationId,ToLocationId,MovementType,MovedAtUtc,PerformedByUid,Reason)
            VALUES(@idUnidad,@ubicacion,@ubicacion,'DISCARDED',@ahora,@actor,@evidencia);
        END;
        IF @disposicion='LEVANTAR_BLOQUEO'
            UPDATE inv.UnitBlock SET ReleasedAtUtc=@ahora,ReleasedByUid=@actor
            WHERE ConservationIncidentId=@id AND BloodUnitId=@idUnidad AND ReleasedAtUtc IS NULL;
        UPDATE inv.ConservationIncidentUnit SET
            AssessmentStatus=CASE @disposicion WHEN 'BAJA' THEN 'DISCARDED' WHEN 'LEVANTAR_BLOQUEO' THEN 'CLEARED' ELSE 'QUARANTINED' END,
            AssessmentNotes=@evidencia,AssessedAtUtc=@ahora,AssessedByUid=@actor
        WHERE ConservationIncidentId=@id AND BloodUnitId=@idUnidad;
        IF NOT EXISTS(SELECT 1 FROM inv.ConservationIncidentUnit
            WHERE ConservationIncidentId=@id AND AssessmentStatus IN ('PENDING','QUARANTINED'))
            UPDATE inv.ConservationIncident SET ResolvedAtUtc=@ahora,Resolution=N'Disposiciones registradas por unidad.' WHERE ConservationIncidentId=@id;
    END;
    COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE inv.ConfirmBackupPower
    @incidencia uniqueidentifier,@op uniqueidentifier,@actor uniqueidentifier,@estado varchar(20),@recuperado bit,@evidencia nvarchar(500)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @repetido bit,@id bigint,@equipo int,@ahora datetime2(3)=SYSUTCDATETIME();
    DECLARE @datos nvarchar(max)=(SELECT @estado AS estado,@recuperado AS recuperado,@evidencia AS evidencia FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    BEGIN TRY
    BEGIN TRANSACTION;
    EXEC audit.RegisterOperationalReceipt @op,'CONFIRM_BACKUP_POWER',@incidencia,@actor,@datos,@repetido OUTPUT;
    IF @repetido=0
    BEGIN
        SELECT @id=ConservationIncidentId,@equipo=EquipmentId FROM inv.ConservationIncident WITH(UPDLOCK,HOLDLOCK)
        WHERE IncidentUid=@incidencia AND IncidentType='POWER_FAILURE' AND ResolvedAtUtc IS NULL;
        IF @id IS NULL OR @equipo IS NULL THROW 51404,'Contingencia eléctrica activa inexistente.',1;
        IF @estado NOT IN ('ACTIVE','FAILED') OR (@estado='FAILED' AND @recuperado=1) THROW 51409,'Resultado incompatible.',1;
        UPDATE inv.RefrigerationEquipment SET BackupPowerStatus=@estado,
            OperationalStatus=CASE WHEN OperationalStatus='MAINTENANCE' THEN OperationalStatus WHEN @recuperado=1 THEN 'OPERATIONAL'
                                   WHEN @estado='FAILED' THEN 'OUT_OF_SERVICE' ELSE 'WARNING' END
        WHERE EquipmentId=@equipo AND IsActive=1;
        IF @@ROWCOUNT=0 THROW 51409,'El equipo está inactivo.',1;
        INSERT inv.PowerContingencyObservation(OperationUid,ConservationIncidentId,BackupStatus,EquipmentRecovered,Notes,RecordedAtUtc,RecordedByUid)
        VALUES(@op,@id,@estado,@recuperado,@evidencia,@ahora,@actor);
    END;
    COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE req.EditSupplyRequest
    @solicitud uniqueidentifier,@modulo varchar(20),@op uniqueidentifier,@actor uniqueidentifier,
    @cantidad int,@prioridad varchar(12),@motivo nvarchar(500)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @repetido bit,@id bigint,@linea bigint,@estado varchar(24),@nuevo varchar(24),
        @entregadas int,@reservadas int,@ahora datetime2(3)=SYSUTCDATETIME();
    DECLARE @datos nvarchar(max)=(SELECT @modulo AS modulo,@cantidad AS cantidad,@prioridad AS prioridad,@motivo AS motivo FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    BEGIN TRY
    BEGIN TRANSACTION;
    SELECT @id=HospitalRequestId,@estado=Status FROM req.HospitalRequest WITH(UPDLOCK,HOLDLOCK)
    WHERE RequestUid=@solicitud AND SourceModuleCode=@modulo;
    IF @id IS NULL THROW 51404,'Folio inexistente.',1;
    EXEC audit.RegisterOperationalReceipt @op,'EDIT_SUPPLY_REQUEST',@solicitud,@actor,@datos,@repetido OUTPUT;
    IF @repetido=0
    BEGIN
        IF @estado IN ('CANCELLED','REJECTED','FULFILLED') THROW 51409,'La solicitud ya se cerró.',1;
        IF (SELECT COUNT(*) FROM req.HospitalRequestLine WHERE HospitalRequestId=@id)<>1
            THROW 51409,'La solicitud no tiene una partida única.',1;
        SELECT @linea=HospitalRequestLineId FROM req.HospitalRequestLine WHERE HospitalRequestId=@id;
        SELECT @entregadas=COUNT(*) FROM req.DeliveryUnit u JOIN req.Delivery d ON d.DeliveryId=u.DeliveryId AND d.Status<>'CANCELLED'
            WHERE u.HospitalRequestLineId=@linea;
        SELECT @reservadas=COUNT(*) FROM req.UnitReservation WHERE HospitalRequestLineId=@linea AND Status='ACTIVE';
        IF @cantidad<1 OR @cantidad<@entregadas+@reservadas THROW 51409,'La cantidad es menor a la que ya está entregada o reservada.',1;
        SET @nuevo=CASE WHEN @cantidad=@entregadas THEN 'FULFILLED' WHEN @estado='CORRECTION_REQUIRED' THEN 'UNDER_REVIEW' ELSE @estado END;
        UPDATE req.HospitalRequest SET Status=@nuevo,Priority=@prioridad WHERE HospitalRequestId=@id;
        UPDATE req.HospitalRequestLine SET RequestedQuantity=@cantidad,
            LineStatus=CASE WHEN @nuevo='FULFILLED' THEN 'FULFILLED' ELSE LineStatus END WHERE HospitalRequestLineId=@linea;
        INSERT req.RequestStatusHistory(HospitalRequestId,PreviousStatus,NewStatus,ChangedAtUtc,ChangedByUid,Reason)
        VALUES(@id,@estado,@nuevo,@ahora,@actor,@motivo);
    END;
    COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE req.ReviewSupplyRequest
    @solicitud uniqueidentifier,@op uniqueidentifier,@actor uniqueidentifier,@decision varchar(24),
    @prioridad varchar(12),@triage uniqueidentifier,@motivo nvarchar(500)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @repetido bit,@id bigint,@estado varchar(24),@nuevo varchar(24),@ahora datetime2(3)=SYSUTCDATETIME();
    DECLARE @datos nvarchar(max)=(SELECT @decision AS decision,@prioridad AS prioridad,@triage AS triage,@motivo AS motivo FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    BEGIN TRY
    BEGIN TRANSACTION;
    SELECT @id=HospitalRequestId,@estado=Status FROM req.HospitalRequest WITH(UPDLOCK,HOLDLOCK) WHERE RequestUid=@solicitud;
    IF @id IS NULL THROW 51404,'Folio inexistente.',1;
    EXEC audit.RegisterOperationalReceipt @op,'REVIEW_SUPPLY_REQUEST',@solicitud,@actor,@datos,@repetido OUTPUT;
    IF @repetido=0
    BEGIN
        IF @estado NOT IN ('RECEIVED','UNDER_REVIEW','ACCEPTED','CORRECTION_REQUIRED') OR EXISTS(
            SELECT 1 FROM req.Delivery WHERE HospitalRequestId=@id AND Status<>'CANCELLED')
            THROW 51409,'Hay un despacho previo o el estado impide la revisión.',1;
        SET @nuevo=CASE @decision WHEN 'ACEPTAR' THEN 'ACCEPTED' WHEN 'PEDIR_CORRECCION' THEN 'CORRECTION_REQUIRED'
            WHEN 'RECHAZAR' THEN 'REJECTED' END;
        IF @nuevo IS NULL THROW 51409,'Decision invalida.',1;
        IF @nuevo<>'ACCEPTED'
            UPDATE u SET Status='RELEASED',ReleasedAtUtc=@ahora,ReleasedByUid=@actor
            FROM req.UnitReservation u JOIN req.HospitalRequestLine l ON l.HospitalRequestLineId=u.HospitalRequestLineId
            WHERE l.HospitalRequestId=@id AND u.Status='ACTIVE';
        UPDATE req.HospitalRequest SET Status=@nuevo,Priority=@prioridad,TriageUid=COALESCE(@triage,TriageUid) WHERE HospitalRequestId=@id;
        UPDATE req.HospitalRequestLine SET LineStatus=CASE @nuevo WHEN 'ACCEPTED' THEN 'ACCEPTED'
            WHEN 'REJECTED' THEN 'REJECTED' ELSE 'PENDING' END WHERE HospitalRequestId=@id;
        INSERT req.RequestStatusHistory(HospitalRequestId,PreviousStatus,NewStatus,ChangedAtUtc,ChangedByUid,Reason)
        VALUES(@id,@estado,@nuevo,@ahora,@actor,@motivo);
    END;
    COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
GRANT EXECUTE ON OBJECT::inv.RecordTemperature TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::inv.ReadEquipmentTemperature TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::inv.ReadRefrigerationEquipment TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::inv.ResolveConservationUnit TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::inv.ConfirmBackupPower TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::req.EditSupplyRequest TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::req.ReviewSupplyRequest TO BancoSangreApplicationRole;
GO
