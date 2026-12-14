USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'req.EarlyReleaseRequest', N'RequestProtocolVersion') IS NULL
    ALTER TABLE req.EarlyReleaseRequest ADD RequestProtocolVersion varchar(40) NULL;
IF COL_LENGTH(N'req.ReturnRequest', N'ResolutionProtocolVersion') IS NULL
    ALTER TABLE req.ReturnRequest ADD ResolutionProtocolVersion varchar(40) NULL;
GO
CREATE OR ALTER PROCEDURE req.RequestEarlyRelease
    @uid uniqueidentifier, @solicitud uniqueidentifier, @medico uniqueidentifier, @motivo nvarchar(500), @unidades nvarchar(max), @protocolo varchar(40)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @protocolo = '' OR @protocolo LIKE 'DEMO%'
        THROW 51262, 'No se configuró un protocolo aprobado.', 1;
    BEGIN TRANSACTION;
    DECLARE @solicitudId bigint, @prioridad varchar(12), @estado varchar(24),
        @solicitudPrevia bigint, @medicoPrevio uniqueidentifier, @motivoPrevio nvarchar(500), @unidadesPrevias nvarchar(max), @versionPrevia varchar(40);
    SELECT @solicitudId = HospitalRequestId, @prioridad = Priority, @estado = Status
    FROM req.HospitalRequest WITH (UPDLOCK, HOLDLOCK)
    WHERE RequestUid = @solicitud AND SourceModuleCode = 'URGENCIAS';
    IF @solicitudId IS NULL THROW 51261, 'Solicitud de Urgencias inexistente.', 1;

    SELECT @solicitudPrevia = HospitalRequestId, @medicoPrevio = RequestedByUid, @motivoPrevio = Reason, @unidadesPrevias = UnitsJson, @versionPrevia = RequestProtocolVersion
    FROM req.EarlyReleaseRequest WITH (UPDLOCK, HOLDLOCK) WHERE RequestUid = @uid;
    IF @solicitudPrevia IS NOT NULL
    BEGIN
        IF @solicitudPrevia <> @solicitudId OR @medicoPrevio <> @medico
            OR @motivoPrevio COLLATE Latin1_General_100_BIN2 <> @motivo COLLATE Latin1_General_100_BIN2
            OR @unidadesPrevias <> @unidades OR ISNULL(@versionPrevia, '') <> ISNULL(@protocolo, '')
            THROW 51262, 'El UID de liberación ya se utilizó con otros datos.', 1;
        COMMIT TRANSACTION;
        SELECT 1;
        RETURN;
    END;
    IF @prioridad <> 'URGENTE' OR @estado IN ('CANCELLED','REJECTED','FULFILLED','CORRECTION_REQUIRED')
        THROW 51262, 'La solicitud no admite liberación anticipada.', 1;
    INSERT req.EarlyReleaseRequest (RequestUid, HospitalRequestId, RequestedByUid, RequestedAtUtc, Reason, UnitsJson, RequestProtocolVersion)
    VALUES (@uid, @solicitudId, @medico, SYSUTCDATETIME(), @motivo, @unidades, @protocolo);
    COMMIT TRANSACTION;
    SELECT 0;
END;
GO
CREATE OR ALTER PROCEDURE req.IssueEarlyRelease @uid uniqueidentifier, @operador uniqueidentifier, @protocolo varchar(40)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @protocolo = '' OR @protocolo LIKE 'DEMO%'
        THROW 51262, 'No se configuró un protocolo aprobado.', 1;
    SET ANSI_PADDING ON;
    SET ANSI_WARNINGS ON;
    SET ARITHABORT ON;
    SET CONCAT_NULL_YIELDS_NULL ON;
    SET NUMERIC_ROUNDABORT OFF;
    BEGIN TRANSACTION;
    DECLARE @solicitudId bigint, @solicitud uniqueidentifier, @linea bigint, @componente varchar(40),
        @estado varchar(24), @prioridad varchar(12), @medico uniqueidentifier, @motivo nvarchar(500),
        @pedida datetime2(3), @ahora datetime2(3), @unidades nvarchar(max), @entrega bigint,
        @liberacion bigint, @autorizante uniqueidentifier, @version varchar(40);
    SELECT @solicitudId = HospitalRequestId FROM req.EarlyReleaseRequest WHERE RequestUid = @uid;
    IF @solicitudId IS NULL THROW 51261, 'Liberación anticipada inexistente.', 1;
    SELECT @solicitud = RequestUid, @estado = Status, @prioridad = Priority
    FROM req.HospitalRequest WITH (UPDLOCK, HOLDLOCK) WHERE HospitalRequestId = @solicitudId;

    SELECT @medico = RequestedByUid, @motivo = Reason, @pedida = RequestedAtUtc, @unidades = UnitsJson,
        @entrega = DeliveryId, @liberacion = EmergencyReleaseId, @version = RequestProtocolVersion
    FROM req.EarlyReleaseRequest WITH (UPDLOCK, HOLDLOCK) WHERE RequestUid = @uid;
    IF ISNULL(@version, '') <> ISNULL(@protocolo, '')
        THROW 51262, 'La liberación no fue solicitada con el protocolo vigente.', 1;
    IF @entrega IS NOT NULL
    BEGIN
        SELECT @autorizante = BloodBankAuthorizerUid FROM req.EmergencyRelease WHERE EmergencyReleaseId = @liberacion;
        IF @autorizante <> @operador THROW 51262, 'La operación ya fue autorizada por otro operador.', 1;
        COMMIT TRANSACTION;
        SELECT 1;
        RETURN;
    END;
    IF @medico = @operador OR @prioridad <> 'URGENTE'
        OR @estado IN ('CANCELLED','REJECTED','FULFILLED','CORRECTION_REQUIRED')
        THROW 51262, 'La solicitud no admite liberación anticipada.', 1;
    IF (SELECT COUNT(*) FROM req.HospitalRequestLine WHERE HospitalRequestId = @solicitudId) <> 1
        THROW 51262, 'La operación requiere una solicitud de una partida.', 1;
    SELECT @linea = HospitalRequestLineId, @componente = ComponentCode FROM req.HospitalRequestLine WHERE HospitalRequestId = @solicitudId;

    DECLARE @ids table (Uid uniqueidentifier PRIMARY KEY, Id bigint NULL);
    INSERT @ids (Uid) SELECT TRY_CONVERT(uniqueidentifier, value) FROM OPENJSON(@unidades);
    DECLARE @total int = (SELECT COUNT(*) FROM @ids);
    IF @total NOT BETWEEN 1 AND 50 OR EXISTS (SELECT 1 FROM req.vw_RequestBalance
        WHERE RequestUid = @solicitud AND Reserved + Delivered + @total > RequestedQuantity)
        THROW 51262, 'La solicitud no tiene saldo libre para esas unidades.', 1;

    -- Mismo orden de bloqueo de unidades que el despacho ordinario.
    DECLARE @actual uniqueidentifier = (SELECT MIN(Uid) FROM @ids), @unidad bigint;
    WHILE @actual IS NOT NULL
    BEGIN
        SET @unidad = NULL;
        SELECT @unidad = BloodUnitId FROM inv.BloodUnit WITH (UPDLOCK, HOLDLOCK) WHERE UnitUid = @actual;
        IF @unidad IS NULL THROW 51261, 'Unidad inexistente.', 1;
        UPDATE @ids SET Id = @unidad WHERE Uid = @actual;
        SELECT @actual = MIN(Uid) FROM @ids WHERE Uid > @actual;
    END;
    IF EXISTS (
        SELECT 1 FROM @ids i
        LEFT JOIN inv.vw_EligibleBloodUnit u ON u.BloodUnitId = i.Id AND u.ComponentCode = @componente
        OUTER APPLY (
            SELECT TOP (1) a.Result FROM req.CompatibilityAssessment a
            WHERE a.BloodUnitId = i.Id AND a.HospitalRequestLineId = @linea AND a.AssessmentType = 'CROSSMATCH'
            ORDER BY a.CompatibilityAssessmentId DESC
        ) cruce
        WHERE u.BloodUnitId IS NULL OR (cruce.Result IS NOT NULL AND cruce.Result <> 'PENDING')
            OR EXISTS (SELECT 1 FROM req.UnitReservation r WHERE r.BloodUnitId = i.Id AND r.Status = 'ACTIVE')
    )
        THROW 51262, 'Una unidad no es elegible, está reservada o ya tiene resultado de cruce.', 1;

    SET @ahora = SYSUTCDATETIME();
    INSERT req.EmergencyRelease (HospitalRequestId, ReleaseMode, Reason, RequestingClinicianUid,
        BloodBankAuthorizerUid, ProtocolVersion, RequestedAtUtc, AuthorizedAtUtc, Status)
    VALUES (@solicitudId, 'EARLY_COMPATIBILITY_PENDING', @motivo, @medico, @operador, COALESCE(@protocolo, 'DEMO-F5-1'), @pedida, @ahora, 'ISSUED');
    SET @liberacion = SCOPE_IDENTITY();
    INSERT req.EmergencyReleaseUnit (EmergencyReleaseId, BloodUnitId, CompatibilityPending)
    SELECT @liberacion, Id, 1 FROM @ids;
    INSERT req.Delivery (SourceDeliveryUid, HospitalRequestId, DeliveredAtUtc, DeliveredByUid, Status)
    VALUES (NEWID(), @solicitudId, @ahora, @operador, 'ISSUED');
    SET @entrega = SCOPE_IDENTITY();
    INSERT req.DeliveryUnit (DeliveryId, HospitalRequestLineId, BloodUnitId, EmergencyReleaseUnitId)
    SELECT @entrega, @linea, BloodUnitId, EmergencyReleaseUnitId
    FROM req.EmergencyReleaseUnit WHERE EmergencyReleaseId = @liberacion;
    INSERT inv.UnitMovement (BloodUnitId, FromLocationId, ToLocationId, MovementType, MovedAtUtc, PerformedByUid, Reason)
    SELECT u.BloodUnitId, u.CurrentLocationId, u.CurrentLocationId, 'DELIVERED', @ahora, @operador, @motivo
    FROM inv.BloodUnit u JOIN @ids i ON i.Id = u.BloodUnitId;
    UPDATE u SET Status = 'DELIVERED' FROM inv.BloodUnit u JOIN @ids i ON i.Id = u.BloodUnitId;
    UPDATE req.HospitalRequest SET Status = CASE WHEN
        (SELECT Delivered FROM req.vw_RequestBalance WHERE RequestUid = @solicitud)
        = (SELECT RequestedQuantity FROM req.HospitalRequestLine WHERE HospitalRequestLineId = @linea)
        THEN 'FULFILLED' ELSE 'PARTIALLY_FULFILLED' END WHERE HospitalRequestId = @solicitudId;
    UPDATE req.EarlyReleaseRequest SET EmergencyReleaseId = @liberacion, DeliveryId = @entrega WHERE RequestUid = @uid;
    COMMIT TRANSACTION;
    SELECT 0;
END;
GO
CREATE OR ALTER PROCEDURE req.ResolveUnitReturn
    @uid uniqueidentifier, @operacion uniqueidentifier, @operador uniqueidentifier, @decision varchar(24),
    @motivo nvarchar(500), @evidencia nvarchar(500) = NULL, @protocolo varchar(40)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @protocolo = '' OR @protocolo LIKE 'DEMO%'
        THROW 51230, 'No se configuró un protocolo aprobado.', 1;
    IF @decision IS NULL OR @decision NOT IN ('REINCORPORAR','RECHAZAR','BAJA')
        OR NULLIF(LTRIM(RTRIM(@motivo)), N'') IS NULL
        OR (@decision = 'REINCORPORAR' AND NULLIF(LTRIM(RTRIM(@evidencia)), N'') IS NULL)
        THROW 51230, 'Datos de resolución incompletos.', 1;
    BEGIN TRANSACTION;
    DECLARE @id bigint, @entregaUnidad bigint, @unidad bigint, @estado varchar(20), @ubicacion int, @estadoUnidad varchar(20),
        @idPrevio uniqueidentifier, @actorPrevio uniqueidentifier, @decisionPrevia varchar(24),
        @motivoPrevio nvarchar(500), @evidenciaPrevia nvarchar(500), @ahora datetime2(3), @versionPrevia varchar(40);
    SELECT @id = ReturnRequestId, @entregaUnidad = DeliveryUnitId FROM req.ReturnRequest WHERE ReturnRequestUid = @uid;
    IF @id IS NULL THROW 51231, 'Devolución inexistente.', 1;
    SELECT @unidad = BloodUnitId FROM req.DeliveryUnit WHERE DeliveryUnitId = @entregaUnidad;
    SELECT @estadoUnidad = Status, @ubicacion = CurrentLocationId
    FROM inv.BloodUnit WITH (UPDLOCK, HOLDLOCK) WHERE BloodUnitId = @unidad;
    SELECT @entregaUnidad = DeliveryUnitId FROM req.DeliveryUnit WITH (UPDLOCK, HOLDLOCK) WHERE DeliveryUnitId = @entregaUnidad;
    SELECT @estado = Status, @idPrevio = ResolutionOperationUid, @actorPrevio = ResolvedByUid, @decisionPrevia = ResolutionCode,
        @motivoPrevio = ResolutionReason, @evidenciaPrevia = ResolutionEvidence, @versionPrevia = ResolutionProtocolVersion
    FROM req.ReturnRequest WITH (UPDLOCK, HOLDLOCK) WHERE ReturnRequestId = @id;
    IF @idPrevio IS NOT NULL
    BEGIN
        IF @idPrevio <> @operacion OR @actorPrevio <> @operador OR @decisionPrevia <> @decision
            OR ISNULL(@versionPrevia, '') <> ISNULL(@protocolo, '')
            OR @motivoPrevio COLLATE Latin1_General_100_BIN2 <> @motivo COLLATE Latin1_General_100_BIN2
            OR COALESCE(@evidenciaPrevia, N'') COLLATE Latin1_General_100_BIN2 <> COALESCE(@evidencia, N'') COLLATE Latin1_General_100_BIN2
            THROW 51232, 'La resolución ya fue registrada con otros datos.', 1;
        COMMIT TRANSACTION;
        SELECT 1;
        RETURN;
    END;
    IF @protocolo IS NOT NULL AND @decision = 'REINCORPORAR' AND EXISTS (
        SELECT 1 FROM req.DeliveryUnit du JOIN req.EmergencyReleaseUnit eu ON eu.EmergencyReleaseUnitId = du.EmergencyReleaseUnitId
        WHERE du.DeliveryUnitId = @entregaUnidad AND eu.CompatibilityPending = 1)
        THROW 51232, 'La unidad tiene un cruce de urgencia pendiente.', 1;
    IF @estado <> 'RECEIVED_FOR_REVIEW' OR @estadoUnidad <> 'DELIVERED'
        OR EXISTS (SELECT 1 FROM req.UnitOutcome WHERE DeliveryUnitId = @entregaUnidad AND OutcomeCode = 'TRANSFUSED')
        THROW 51232, 'La unidad no admite una resolución de devolución.', 1;

    SET @ahora = SYSUTCDATETIME();
    UPDATE req.ReturnRequest SET Status = CASE @decision WHEN 'REINCORPORAR' THEN 'ACCEPTED'
            WHEN 'RECHAZAR' THEN 'REJECTED' ELSE 'DISPOSED' END,
        ResolutionOperationUid = @operacion, ResolutionProtocolVersion = @protocolo, ResolutionCode = @decision, ResolvedByUid = @operador,
        ResolvedAtUtc = @ahora, ResolutionReason = @motivo, ResolutionEvidence = @evidencia
    WHERE ReturnRequestId = @id;
    IF @decision IN ('REINCORPORAR','BAJA')
    BEGIN
        UPDATE inv.BloodUnit SET Status = CASE @decision WHEN 'REINCORPORAR' THEN 'AVAILABLE' ELSE 'DISCARDED' END
        WHERE BloodUnitId = @unidad;
        IF @decision = 'REINCORPORAR' AND NOT EXISTS (SELECT 1 FROM inv.vw_EligibleBloodUnit WHERE BloodUnitId = @unidad)
            THROW 51232, 'La unidad no cumple la elegibilidad de inventario.', 1;
        INSERT inv.UnitMovement (BloodUnitId, FromLocationId, ToLocationId, MovementType, MovedAtUtc, PerformedByUid, Reason)
        VALUES (@unidad, @ubicacion, @ubicacion, CASE @decision WHEN 'REINCORPORAR' THEN 'RETURNED' ELSE 'DISCARDED' END,
            @ahora, @operador, @motivo);
    END;
    COMMIT TRANSACTION;
    SELECT 0;
END;
GO
CREATE OR ALTER PROCEDURE req.RequestEarlyReleaseDemo
    @uid uniqueidentifier, @solicitud uniqueidentifier, @medico uniqueidentifier, @motivo nvarchar(500), @unidades nvarchar(max)
AS
    EXEC req.RequestEarlyRelease @uid, @solicitud, @medico, @motivo, @unidades, @protocolo = NULL;
GO
CREATE OR ALTER PROCEDURE req.IssueEarlyReleaseDemo @uid uniqueidentifier, @operador uniqueidentifier
AS
    EXEC req.IssueEarlyRelease @uid, @operador, @protocolo = NULL;
GO
CREATE OR ALTER PROCEDURE req.ResolveUnitReturnDemo
    @uid uniqueidentifier, @operacion uniqueidentifier, @operador uniqueidentifier, @decision varchar(24),
    @motivo nvarchar(500), @evidencia nvarchar(500) = NULL
AS
    EXEC req.ResolveUnitReturn @uid, @operacion, @operador, @decision, @motivo, @evidencia, @protocolo = NULL;
GO
GRANT EXECUTE ON OBJECT::req.RequestEarlyRelease TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::req.IssueEarlyRelease TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::req.ResolveUnitReturn TO BancoSangreApplicationRole;
GO
CREATE OR ALTER PROCEDURE req.ApplySupplyOperation
    @accion varchar(12), @solicitud uniqueidentifier, @unidades nvarchar(max), @operador uniqueidentifier,
    @muestra uniqueidentifier = NULL, @compatible bit = NULL, @operacion uniqueidentifier = NULL,
    @protocolo varchar(40) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET ANSI_NULLS ON;
    SET QUOTED_IDENTIFIER ON;
    SET ANSI_PADDING ON;
    SET ANSI_WARNINGS ON;
    SET ARITHABORT ON;
    SET CONCAT_NULL_YIELDS_NULL ON;
    SET NUMERIC_ROUNDABORT OFF;
    BEGIN TRANSACTION;
    DECLARE @solicitudId bigint, @linea bigint, @componente varchar(40), @cantidad int, @estado varchar(24),
        @ahora datetime2(3) = SYSUTCDATETIME(), @entregaId bigint, @entregaUid uniqueidentifier, @resultado int = 0;
    SELECT @solicitudId = HospitalRequestId, @estado = Status FROM req.HospitalRequest WITH (UPDLOCK, HOLDLOCK)
        WHERE RequestUid = @solicitud;
    IF @solicitudId IS NULL THROW 51201, 'Solicitud inexistente.', 1;
    IF (SELECT COUNT(*) FROM req.HospitalRequestLine WHERE HospitalRequestId = @solicitudId) <> 1
        THROW 51203, 'La operación requiere una solicitud de una partida.', 1;
    SELECT @linea = HospitalRequestLineId, @componente = ComponentCode, @cantidad = RequestedQuantity
        FROM req.HospitalRequestLine WHERE HospitalRequestId = @solicitudId;

    DECLARE @pedidas table (Uid uniqueidentifier PRIMARY KEY);
    INSERT @pedidas SELECT TRY_CONVERT(uniqueidentifier, value) FROM OPENJSON(@unidades);
    DECLARE @total int = (SELECT COUNT(*) FROM @pedidas);
    IF @total NOT BETWEEN 1 AND 50 OR (@accion <> 'ENTREGAR' AND @total <> 1)
        THROW 51203, 'Número de unidades inválido.', 1;

    IF @accion = 'ENTREGAR'
    BEGIN
        DECLARE @solicitudPrevia bigint;
        SELECT @entregaId = DeliveryId, @entregaUid = DeliveryUid, @solicitudPrevia = HospitalRequestId
        FROM req.Delivery WITH (UPDLOCK, HOLDLOCK) WHERE SourceDeliveryUid = @operacion;
        IF @entregaId IS NOT NULL
        BEGIN
            SET @resultado = 2;
            IF @solicitudPrevia = @solicitudId
                AND (SELECT COUNT(*) FROM req.DeliveryUnit WHERE DeliveryId = @entregaId) = @total
                AND NOT EXISTS (
                    SELECT Uid FROM @pedidas EXCEPT
                    SELECT u.UnitUid FROM req.DeliveryUnit d JOIN inv.BloodUnit u ON u.BloodUnitId = d.BloodUnitId
                    WHERE d.DeliveryId = @entregaId
                )
                SET @resultado = 1;
            COMMIT TRANSACTION;
            SELECT @resultado AS Codigo, @entregaUid AS DeliveryUid;
            RETURN;
        END;
    END;
    IF @estado IN ('CANCELLED','REJECTED','CORRECTION_REQUIRED')
        OR (@estado = 'FULFILLED' AND (@accion <> 'CRUCE' OR @protocolo IS NULL))
        THROW 51203, 'La solicitud no admite esta operación.', 1;

    -- Bloquea las filas de unidad en el mismo orden en que se adquirieron las reservas a competir.
    DECLARE @ids table (Uid uniqueidentifier PRIMARY KEY, Id bigint NOT NULL);
    DECLARE @actual uniqueidentifier, @id bigint;
    SELECT @actual = MIN(Uid) FROM @pedidas;
    WHILE @actual IS NOT NULL
    BEGIN
        SET @id = NULL;
        SELECT @id = BloodUnitId FROM inv.BloodUnit WITH (UPDLOCK, HOLDLOCK) WHERE UnitUid = @actual;
        IF @id IS NULL THROW 51201, 'Unidad inexistente.', 1;
        INSERT @ids VALUES (@actual, @id);
        SELECT @actual = MIN(Uid) FROM @pedidas WHERE Uid > @actual;
    END;
    SELECT @id = MIN(Id) FROM @ids;
    DECLARE @unidadUrgente bigint, @crucePendiente bit;
    IF @accion = 'CRUCE' AND @protocolo IS NOT NULL
        SELECT TOP (1) @unidadUrgente = eu.EmergencyReleaseUnitId, @crucePendiente = eu.CompatibilityPending
        FROM req.Delivery d
        JOIN req.DeliveryUnit du ON du.DeliveryId = d.DeliveryId
        JOIN req.EmergencyReleaseUnit eu WITH (UPDLOCK, HOLDLOCK) ON eu.EmergencyReleaseUnitId = du.EmergencyReleaseUnitId
        WHERE d.HospitalRequestId = @solicitudId AND du.HospitalRequestLineId = @linea
            AND du.BloodUnitId = @id AND d.Status <> 'CANCELLED'
        ORDER BY du.DeliveryUnitId DESC;
    IF @estado = 'FULFILLED' AND @unidadUrgente IS NULL
        THROW 51203, 'La solicitud no admite esta operación.', 1;

    IF @unidadUrgente IS NULL AND @accion <> 'CERRAR' AND EXISTS (
        SELECT 1 FROM @ids i LEFT JOIN inv.vw_EligibleBloodUnit u ON u.BloodUnitId = i.Id AND u.ComponentCode = @componente
        WHERE u.BloodUnitId IS NULL
    )
        THROW 51204, 'Una unidad está bloqueada, vencida o no es elegible.', 1;

    IF @accion = 'CRUCE'
    BEGIN
        DECLARE @muestraId bigint;
        SELECT @muestraId = SampleId FROM don.Sample WITH (HOLDLOCK)
        WHERE SampleUid = @muestra AND HospitalRequestId = @solicitudId AND Status <> 'REJECTED';
        IF @muestraId IS NULL
            THROW 51204, 'La muestra no pertenece a la solicitud o está rechazada.', 1;
        IF @unidadUrgente IS NOT NULL
        BEGIN
            IF @crucePendiente = 0
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM req.CompatibilityAssessment
                    WHERE HospitalRequestLineId = @linea AND BloodUnitId = @id AND AssessmentType = 'CROSSMATCH'
                      AND SampleId = @muestraId AND PerformedByUid = @operador AND ProtocolVersion = @protocolo
                      AND Result = CASE WHEN @compatible = 1 THEN 'COMPATIBLE' ELSE 'INCOMPATIBLE' END)
                    THROW 51204, 'La unidad ya tiene un resultado de seguimiento.', 1;
                COMMIT TRANSACTION;
                SELECT * FROM req.vw_RequestBalance WHERE RequestUid = @solicitud;
                RETURN;
            END;
            UPDATE req.EmergencyReleaseUnit SET CompatibilityPending = 0 WHERE EmergencyReleaseUnitId = @unidadUrgente;
        END
        ELSE IF EXISTS (SELECT 1 FROM req.UnitReservation WHERE BloodUnitId = @id AND Status = 'ACTIVE')
            THROW 51204, 'Cierra la reserva antes de cambiar el cruce.', 1;
        INSERT req.CompatibilityAssessment (HospitalRequestLineId, BloodUnitId, AssessmentType, Result,
            TestedAtUtc, PerformedByUid, ProtocolVersion, SampleId)
        VALUES (@linea, @id, 'CROSSMATCH', CASE WHEN @compatible = 1 THEN 'COMPATIBLE' ELSE 'INCOMPATIBLE' END,
            @ahora, @operador, COALESCE(@protocolo, 'DEMO'), @muestraId);
    END
    ELSE IF @accion = 'CERRAR'
    BEGIN
        UPDATE req.UnitReservation SET Status = 'RELEASED', ReleasedAtUtc = @ahora, ReleasedByUid = @operador
        WHERE BloodUnitId = @id AND HospitalRequestLineId = @linea AND Status = 'ACTIVE';
        IF @@ROWCOUNT = 0 THROW 51204, 'No existe una reserva activa para el folio.', 1;
    END
    ELSE
    BEGIN
        IF EXISTS (
            SELECT 1 FROM @ids i OUTER APPLY (
                SELECT TOP (1) a.Result, a.SampleId, a.ProtocolVersion FROM req.CompatibilityAssessment a
                WHERE a.BloodUnitId = i.Id AND a.HospitalRequestLineId = @linea AND a.AssessmentType = 'CROSSMATCH'
                ORDER BY a.CompatibilityAssessmentId DESC
            ) cruce
            LEFT JOIN don.Sample m WITH (HOLDLOCK) ON m.SampleId = cruce.SampleId
                AND m.HospitalRequestId = @solicitudId AND m.Status <> 'REJECTED'
            WHERE COALESCE(cruce.Result, '') <> 'COMPATIBLE' OR m.SampleId IS NULL
                OR (@protocolo IS NOT NULL AND cruce.ProtocolVersion COLLATE Latin1_General_100_BIN2 <> @protocolo COLLATE Latin1_General_100_BIN2)
        )
            THROW 51204, 'Una unidad carece de cruce compatible vigente para el folio y su protocolo.', 1;
        IF @accion = 'RESERVAR'
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM req.UnitReservation
                WHERE BloodUnitId = @id AND HospitalRequestLineId = @linea AND Status = 'ACTIVE')
            BEGIN
                IF EXISTS (SELECT 1 FROM req.UnitReservation WHERE BloodUnitId = @id AND Status = 'ACTIVE')
                    THROW 51204, 'La unidad está reservada para otro folio.', 1;
                IF EXISTS (SELECT 1 FROM req.vw_RequestBalance
                    WHERE RequestUid = @solicitud AND Reserved + Delivered >= RequestedQuantity)
                    THROW 51204, 'La solicitud no tiene saldo para reservar.', 1;
                INSERT req.UnitReservation (HospitalRequestLineId, BloodUnitId, Status, ReservedAtUtc, ReservedByUid)
                VALUES (@linea, @id, 'ACTIVE', @ahora, @operador);
                UPDATE req.HospitalRequest SET Status = 'ACCEPTED' WHERE HospitalRequestId = @solicitudId AND Status = 'RECEIVED';
            END;
        END
        ELSE IF @accion = 'ENTREGAR'
        BEGIN
            IF EXISTS (SELECT 1 FROM @ids i WHERE NOT EXISTS (
                SELECT 1 FROM req.UnitReservation u WHERE u.BloodUnitId = i.Id
                AND u.HospitalRequestLineId = @linea AND u.Status = 'ACTIVE'))
                THROW 51204, 'Una unidad no está reservada para esta solicitud.', 1;
            DECLARE @nueva table (Id bigint, Uid uniqueidentifier);
            INSERT req.Delivery (SourceDeliveryUid, HospitalRequestId, DeliveredAtUtc, DeliveredByUid, Status)
            OUTPUT inserted.DeliveryId, inserted.DeliveryUid INTO @nueva
            VALUES (@operacion, @solicitudId, @ahora, @operador, 'ISSUED');
            SELECT @entregaId = Id, @entregaUid = Uid FROM @nueva;
            INSERT req.DeliveryUnit (DeliveryId, HospitalRequestLineId, BloodUnitId, UnitReservationId)
            SELECT @entregaId, @linea, i.Id, u.UnitReservationId FROM @ids i
            JOIN req.UnitReservation u ON u.BloodUnitId = i.Id AND u.HospitalRequestLineId = @linea AND u.Status = 'ACTIVE';
            UPDATE r SET Status = 'CONSUMED', ReleasedAtUtc = @ahora, ReleasedByUid = @operador
            FROM req.UnitReservation r JOIN @ids i ON i.Id = r.BloodUnitId
            WHERE r.HospitalRequestLineId = @linea AND r.Status = 'ACTIVE';
            UPDATE u SET Status = 'DELIVERED' FROM inv.BloodUnit u JOIN @ids i ON i.Id = u.BloodUnitId;
            UPDATE req.HospitalRequest SET Status = CASE WHEN
                (SELECT Delivered FROM req.vw_RequestBalance WHERE RequestUid = @solicitud) = @cantidad
                THEN 'FULFILLED' ELSE 'PARTIALLY_FULFILLED' END WHERE HospitalRequestId = @solicitudId;
        END
        ELSE THROW 51203, 'Operación no reconocida.', 1;
    END;

    COMMIT TRANSACTION;
    IF @accion = 'ENTREGAR' SELECT @resultado AS Codigo, @entregaUid AS DeliveryUid;
    ELSE SELECT * FROM req.vw_RequestBalance WHERE RequestUid = @solicitud;
END;
GO
