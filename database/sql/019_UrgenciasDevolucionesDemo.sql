USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
-- El modo de liberación anticipada definido en el esquema inicial supera los 24 caracteres.
IF COL_LENGTH(N'req.EmergencyRelease', N'ReleaseMode') < 32
BEGIN
    BEGIN TRANSACTION;
    ALTER TABLE req.EmergencyRelease DROP CONSTRAINT CK_EmergencyRelease_Mode;
    ALTER TABLE req.EmergencyRelease ALTER COLUMN ReleaseMode varchar(32) NOT NULL;
    ALTER TABLE req.EmergencyRelease WITH CHECK ADD CONSTRAINT CK_EmergencyRelease_Mode
        CHECK (ReleaseMode IN ('READY_STOCK_FAST_TRACK','EARLY_COMPATIBILITY_PENDING'));
    COMMIT TRANSACTION;
END;
GO
IF OBJECT_ID(N'req.EarlyReleaseRequest', N'U') IS NULL
BEGIN
    CREATE TABLE req.EarlyReleaseRequest
    (
        RequestUid uniqueidentifier NOT NULL CONSTRAINT PK_EarlyReleaseRequest PRIMARY KEY,
        HospitalRequestId bigint NOT NULL REFERENCES req.HospitalRequest(HospitalRequestId),
        RequestedByUid uniqueidentifier NOT NULL,
        RequestedAtUtc datetime2(3) NOT NULL,
        Reason nvarchar(500) NOT NULL,
        UnitsJson nvarchar(max) NOT NULL,
        DeliveryId bigint NULL REFERENCES req.Delivery(DeliveryId),
        EmergencyReleaseId bigint NULL REFERENCES req.EmergencyRelease(EmergencyReleaseId),
        CONSTRAINT CK_EarlyReleaseRequest_Units CHECK (ISJSON(UnitsJson, ARRAY) = 1),
        CONSTRAINT CK_EarlyReleaseRequest_Result CHECK
            ((DeliveryId IS NULL AND EmergencyReleaseId IS NULL) OR (DeliveryId IS NOT NULL AND EmergencyReleaseId IS NOT NULL))
    );
END;
GO
-- Una unidad reincorporada puede volver a salir mediante una NUEVA reserva o autorización.
-- Conserva el historial e impide reutilizar una reserva o autorización ya despachada.
IF EXISTS (SELECT 1 FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID(N'req.DeliveryUnit') AND name = N'UQ_DeliveryUnit_Unit')
BEGIN
    BEGIN TRANSACTION;
    ALTER TABLE req.DeliveryUnit ADD CONSTRAINT UQ_DeliveryUnit_Delivery_BloodUnit UNIQUE (DeliveryId, BloodUnitId);
    CREATE UNIQUE INDEX UX_DeliveryUnit_Reservation ON req.DeliveryUnit(UnitReservationId) WHERE UnitReservationId IS NOT NULL;
    CREATE UNIQUE INDEX UX_DeliveryUnit_Emergency ON req.DeliveryUnit(EmergencyReleaseUnitId) WHERE EmergencyReleaseUnitId IS NOT NULL;
    CREATE INDEX IX_DeliveryUnit_BloodUnit ON req.DeliveryUnit(BloodUnitId);
    ALTER TABLE req.DeliveryUnit DROP CONSTRAINT UQ_DeliveryUnit_Unit;
    COMMIT TRANSACTION;
END;
GO
IF EXISTS (SELECT 1 FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID(N'req.EmergencyReleaseUnit') AND name = N'UQ_EmergencyReleaseUnit_Unit')
BEGIN
    BEGIN TRANSACTION;
    ALTER TABLE req.EmergencyReleaseUnit ADD CONSTRAINT UQ_EmergencyReleaseUnit_Release_BloodUnit UNIQUE (EmergencyReleaseId, BloodUnitId);
    ALTER TABLE req.EmergencyReleaseUnit DROP CONSTRAINT UQ_EmergencyReleaseUnit_Unit;
    COMMIT TRANSACTION;
END;
GO
IF COL_LENGTH(N'req.ReturnRequest', N'ResolutionOperationUid') IS NULL
    ALTER TABLE req.ReturnRequest ADD ResolutionOperationUid uniqueidentifier NULL,
        ResolutionReason nvarchar(500) NULL, ResolutionEvidence nvarchar(500) NULL;
GO
CREATE OR ALTER PROCEDURE req.RequestEarlyReleaseDemo
    @uid uniqueidentifier, @solicitud uniqueidentifier, @medico uniqueidentifier, @motivo nvarchar(500), @unidades nvarchar(max)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @solicitudId bigint, @prioridad varchar(12), @estado varchar(24),
        @solicitudPrevia bigint, @medicoPrevio uniqueidentifier, @motivoPrevio nvarchar(500), @unidadesPrevias nvarchar(max);
    SELECT @solicitudId = HospitalRequestId, @prioridad = Priority, @estado = Status
    FROM req.HospitalRequest WITH (UPDLOCK, HOLDLOCK)
    WHERE RequestUid = @solicitud AND SourceModuleCode = 'URGENCIAS';
    IF @solicitudId IS NULL THROW 51261, 'Solicitud de Urgencias inexistente.', 1;

    SELECT @solicitudPrevia = HospitalRequestId, @medicoPrevio = RequestedByUid, @motivoPrevio = Reason, @unidadesPrevias = UnitsJson
    FROM req.EarlyReleaseRequest WITH (UPDLOCK, HOLDLOCK) WHERE RequestUid = @uid;
    IF @solicitudPrevia IS NOT NULL
    BEGIN
        IF @solicitudPrevia <> @solicitudId OR @medicoPrevio <> @medico
            OR @motivoPrevio COLLATE Latin1_General_100_BIN2 <> @motivo COLLATE Latin1_General_100_BIN2
            OR @unidadesPrevias <> @unidades
            THROW 51262, 'El UID de liberación ya se utilizó con otros datos.', 1;
        COMMIT TRANSACTION;
        SELECT 1;
        RETURN;
    END;
    IF @prioridad <> 'URGENTE' OR @estado IN ('CANCELLED','REJECTED','FULFILLED','CORRECTION_REQUIRED')
        THROW 51262, 'La solicitud no admite liberación anticipada de demostración.', 1;
    INSERT req.EarlyReleaseRequest (RequestUid, HospitalRequestId, RequestedByUid, RequestedAtUtc, Reason, UnitsJson)
    VALUES (@uid, @solicitudId, @medico, SYSUTCDATETIME(), @motivo, @unidades);
    COMMIT TRANSACTION;
    SELECT 0;
END;
GO
CREATE OR ALTER PROCEDURE req.IssueEarlyReleaseDemo @uid uniqueidentifier, @operador uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET ANSI_PADDING ON;
    SET ANSI_WARNINGS ON;
    SET ARITHABORT ON;
    SET CONCAT_NULL_YIELDS_NULL ON;
    SET NUMERIC_ROUNDABORT OFF;
    BEGIN TRANSACTION;
    DECLARE @solicitudId bigint, @solicitud uniqueidentifier, @linea bigint, @componente varchar(40),
        @estado varchar(24), @prioridad varchar(12), @medico uniqueidentifier, @motivo nvarchar(500),
        @pedida datetime2(3), @ahora datetime2(3), @unidades nvarchar(max), @entrega bigint,
        @liberacion bigint, @autorizante uniqueidentifier;
    SELECT @solicitudId = HospitalRequestId FROM req.EarlyReleaseRequest WHERE RequestUid = @uid;
    IF @solicitudId IS NULL THROW 51261, 'Liberación anticipada inexistente.', 1;
    SELECT @solicitud = RequestUid, @estado = Status, @prioridad = Priority
    FROM req.HospitalRequest WITH (UPDLOCK, HOLDLOCK) WHERE HospitalRequestId = @solicitudId;

    SELECT @medico = RequestedByUid, @motivo = Reason, @pedida = RequestedAtUtc, @unidades = UnitsJson,
        @entrega = DeliveryId, @liberacion = EmergencyReleaseId
    FROM req.EarlyReleaseRequest WITH (UPDLOCK, HOLDLOCK) WHERE RequestUid = @uid;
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
        THROW 51262, 'La solicitud no admite liberación anticipada de demostración.', 1;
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
    VALUES (@solicitudId, 'EARLY_COMPATIBILITY_PENDING', @motivo, @medico, @operador, 'DEMO-F5-1', @pedida, @ahora, 'ISSUED');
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
CREATE OR ALTER PROCEDURE req.ResolveUnitReturnDemo
    @uid uniqueidentifier, @operacion uniqueidentifier, @operador uniqueidentifier, @decision varchar(24),
    @motivo nvarchar(500), @evidencia nvarchar(500) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @decision IS NULL OR @decision NOT IN ('REINCORPORAR','RECHAZAR','BAJA')
        OR NULLIF(LTRIM(RTRIM(@motivo)), N'') IS NULL
        OR (@decision = 'REINCORPORAR' AND NULLIF(LTRIM(RTRIM(@evidencia)), N'') IS NULL)
        THROW 51230, 'Datos de resolución incompletos.', 1;
    BEGIN TRANSACTION;
    DECLARE @id bigint, @entregaUnidad bigint, @unidad bigint, @estado varchar(20), @ubicacion int, @estadoUnidad varchar(20),
        @idPrevio uniqueidentifier, @actorPrevio uniqueidentifier, @decisionPrevia varchar(24),
        @motivoPrevio nvarchar(500), @evidenciaPrevia nvarchar(500), @ahora datetime2(3);
    SELECT @id = ReturnRequestId, @entregaUnidad = DeliveryUnitId FROM req.ReturnRequest WHERE ReturnRequestUid = @uid;
    IF @id IS NULL THROW 51231, 'Devolución inexistente.', 1;
    SELECT @unidad = BloodUnitId FROM req.DeliveryUnit WHERE DeliveryUnitId = @entregaUnidad;
    SELECT @estadoUnidad = Status, @ubicacion = CurrentLocationId
    FROM inv.BloodUnit WITH (UPDLOCK, HOLDLOCK) WHERE BloodUnitId = @unidad;
    SELECT @entregaUnidad = DeliveryUnitId FROM req.DeliveryUnit WITH (UPDLOCK, HOLDLOCK) WHERE DeliveryUnitId = @entregaUnidad;
    SELECT @estado = Status, @idPrevio = ResolutionOperationUid, @actorPrevio = ResolvedByUid, @decisionPrevia = ResolutionCode,
        @motivoPrevio = ResolutionReason, @evidenciaPrevia = ResolutionEvidence
    FROM req.ReturnRequest WITH (UPDLOCK, HOLDLOCK) WHERE ReturnRequestId = @id;
    IF @idPrevio IS NOT NULL
    BEGIN
        IF @idPrevio <> @operacion OR @actorPrevio <> @operador OR @decisionPrevia <> @decision
            OR @motivoPrevio COLLATE Latin1_General_100_BIN2 <> @motivo COLLATE Latin1_General_100_BIN2
            OR COALESCE(@evidenciaPrevia, N'') COLLATE Latin1_General_100_BIN2 <> COALESCE(@evidencia, N'') COLLATE Latin1_General_100_BIN2
            THROW 51232, 'La resolución ya fue registrada con otros datos.', 1;
        COMMIT TRANSACTION;
        SELECT 1;
        RETURN;
    END;
    IF @estado <> 'RECEIVED_FOR_REVIEW' OR @estadoUnidad <> 'DELIVERED'
        OR EXISTS (SELECT 1 FROM req.UnitOutcome WHERE DeliveryUnitId = @entregaUnidad AND OutcomeCode = 'TRANSFUSED')
        THROW 51232, 'La unidad no admite una resolución de devolución.', 1;

    SET @ahora = SYSUTCDATETIME();
    UPDATE req.ReturnRequest SET Status = CASE @decision WHEN 'REINCORPORAR' THEN 'ACCEPTED'
            WHEN 'RECHAZAR' THEN 'REJECTED' ELSE 'DISPOSED' END,
        ResolutionOperationUid = @operacion, ResolutionCode = @decision, ResolvedByUid = @operador,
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
GRANT EXECUTE ON OBJECT::req.RequestEarlyReleaseDemo TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::req.IssueEarlyReleaseDemo TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::req.ResolveUnitReturnDemo TO BancoSangreApplicationRole;
GO
-- Preserva acuses de recepción tras resolver y protege la entrega histórica incluso ante un rechazo.
CREATE OR ALTER PROCEDURE req.RequestUnitReturn
    @modulo varchar(20), @entrega uniqueidentifier, @unidad uniqueidentifier,
    @origen uniqueidentifier, @motivo nvarchar(500)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @origen IS NULL OR @origen = '00000000-0000-0000-0000-000000000000'
        OR @motivo IS NULL OR LEN(LTRIM(RTRIM(@motivo))) = 0
        THROW 51230, 'Datos de devolución incompletos.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @id bigint, @uid uniqueidentifier, @previa bigint, @motivoPrevio nvarchar(500),
            @unidadEntrega bigint, @codigo int = 0;
        SELECT @unidadEntrega = du.DeliveryUnitId
        FROM req.DeliveryUnit du WITH (UPDLOCK, HOLDLOCK)
        JOIN req.Delivery d ON d.DeliveryId = du.DeliveryId AND d.Status <> 'CANCELLED'
        JOIN req.HospitalRequest r ON r.HospitalRequestId = d.HospitalRequestId AND r.SourceModuleCode = @modulo
        JOIN inv.BloodUnit u ON u.BloodUnitId = du.BloodUnitId
        WHERE d.DeliveryUid = @entrega AND u.UnitUid = @unidad;
        IF @unidadEntrega IS NULL THROW 51231, 'Entrega o unidad inexistente para el módulo.', 1;
        SELECT @id = ReturnRequestId, @uid = ReturnRequestUid, @previa = DeliveryUnitId, @motivoPrevio = Reason
        FROM req.ReturnRequest WITH (UPDLOCK, HOLDLOCK) WHERE SourceModuleCode = @modulo AND SourceReturnUid = @origen;
        IF @id IS NOT NULL
        BEGIN
            IF @previa <> @unidadEntrega OR @motivoPrevio COLLATE Latin1_General_100_BIN2 <> @motivo COLLATE Latin1_General_100_BIN2
                SET @codigo = 2;
            ELSE SET @codigo = 1;
        END
        ELSE
        BEGIN
            IF EXISTS (SELECT 1 FROM req.UnitOutcome WITH (UPDLOCK, HOLDLOCK) WHERE DeliveryUnitId = @unidadEntrega AND OutcomeCode = 'TRANSFUSED')
                THROW 51232, 'Una unidad transfundida no admite devolución física.', 1;
            IF EXISTS (SELECT 1 FROM req.ReturnRequest WHERE DeliveryUnitId = @unidadEntrega AND (Status IN ('REQUESTED','RECEIVED_FOR_REVIEW','ACCEPTED','DISPOSED') OR ReceivedAtUtc IS NOT NULL))
                THROW 51232, 'La unidad ya tiene una devolución en curso o resuelta.', 1;
            DECLARE @nueva table (Uid uniqueidentifier);
            INSERT req.ReturnRequest (DeliveryUnitId, SourceModuleCode, SourceReturnUid, Reason, Status, RequestedAtUtc)
            OUTPUT inserted.ReturnRequestUid INTO @nueva
            VALUES (@unidadEntrega, @modulo, @origen, @motivo, 'REQUESTED', SYSUTCDATETIME());
            SELECT @uid = Uid FROM @nueva;
        END;
        COMMIT TRANSACTION;
        SELECT @uid AS Uid, @codigo AS Codigo;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE req.ReceiveUnitReturn
    @devolucion uniqueidentifier, @operacion uniqueidentifier, @condicion nvarchar(500), @operador uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @operacion IS NULL OR @operacion = '00000000-0000-0000-0000-000000000000'
        OR @operador IS NULL OR @operador = '00000000-0000-0000-0000-000000000000'
        OR @condicion IS NULL OR LEN(LTRIM(RTRIM(@condicion))) = 0
        THROW 51230, 'Datos de recepción incompletos.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @id bigint, @estado varchar(20), @previa uniqueidentifier, @condicionPrevia nvarchar(500), @responsable uniqueidentifier;
        SELECT @id = ReturnRequestId, @estado = Status, @previa = ReceiptOperationUid,
            @condicionPrevia = ObservedCondition, @responsable = ReceivedByUid
        FROM req.ReturnRequest WITH (UPDLOCK, HOLDLOCK) WHERE ReturnRequestUid = @devolucion;
        IF @id IS NULL THROW 51231, 'Devolución inexistente.', 1;
        IF @previa = @operacion AND @responsable = @operador
            AND @condicionPrevia COLLATE Latin1_General_100_BIN2 = @condicion COLLATE Latin1_General_100_BIN2
        BEGIN
            COMMIT TRANSACTION;
            SELECT 1 AS Codigo;
            RETURN;
        END;
        IF @estado <> 'REQUESTED' THROW 51232, 'La devolución no admite esta recepción.', 1;
        UPDATE req.ReturnRequest SET Status = 'RECEIVED_FOR_REVIEW', ReceivedAtUtc = SYSUTCDATETIME(),
            ReceivedByUid = @operador, ReceiptOperationUid = @operacion, ObservedCondition = @condicion WHERE ReturnRequestId = @id;
        COMMIT TRANSACTION;
        SELECT 0 AS Codigo;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE req.ReportUnitTransfusion
    @modulo varchar(20), @entrega uniqueidentifier, @unidad uniqueidentifier, @origen uniqueidentifier,
    @informado datetime2(3), @actor uniqueidentifier, @hash binary(32)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET ANSI_PADDING ON;
    SET ANSI_WARNINGS ON;
    SET ARITHABORT ON;
    SET CONCAT_NULL_YIELDS_NULL ON;
    SET NUMERIC_ROUNDABORT OFF;
    IF @origen IS NULL OR @origen = '00000000-0000-0000-0000-000000000000' OR @informado IS NULL
        OR @actor IS NULL OR @actor = '00000000-0000-0000-0000-000000000000' OR @hash IS NULL
        THROW 51240, 'Datos de destino incompletos.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @unidadEntrega bigint, @uid uniqueidentifier, @previo binary(32), @previaUnidad bigint, @entregadaEn datetime2(3);
        SELECT @unidadEntrega = du.DeliveryUnitId, @entregadaEn = d.DeliveredAtUtc FROM req.DeliveryUnit du WITH (UPDLOCK, HOLDLOCK)
        JOIN req.Delivery d ON d.DeliveryId = du.DeliveryId AND d.Status <> 'CANCELLED'
        JOIN req.HospitalRequest r ON r.HospitalRequestId = d.HospitalRequestId AND r.SourceModuleCode = @modulo
        JOIN inv.BloodUnit u ON u.BloodUnitId = du.BloodUnitId
        WHERE d.DeliveryUid = @entrega AND u.UnitUid = @unidad;
        IF @unidadEntrega IS NULL THROW 51241, 'Entrega o unidad inexistente para el módulo.', 1;
        SELECT @uid = OutcomeUid, @previo = PayloadHash, @previaUnidad = DeliveryUnitId
        FROM req.UnitOutcome WITH (UPDLOCK, HOLDLOCK) WHERE SourceModuleCode = @modulo AND SourceOutcomeUid = @origen;
        IF @uid IS NOT NULL
        BEGIN
            COMMIT TRANSACTION;
            SELECT @uid AS Uid, CASE WHEN @previaUnidad = @unidadEntrega AND @previo = @hash THEN 1 ELSE 2 END AS Codigo;
            RETURN;
        END;
        IF @informado < @entregadaEn OR @informado > CONVERT(datetime2(3), SYSUTCDATETIME())
            THROW 51243, 'La fecha informada debe estar entre la entrega y la hora actual.', 1;
        IF EXISTS (SELECT 1 FROM req.ReturnRequest WHERE DeliveryUnitId = @unidadEntrega AND (Status IN ('REQUESTED','RECEIVED_FOR_REVIEW','ACCEPTED','DISPOSED') OR ReceivedAtUtc IS NOT NULL))
            THROW 51242, 'La unidad ya está en devolución.', 1;
        IF EXISTS (SELECT 1 FROM req.UnitOutcome WHERE DeliveryUnitId = @unidadEntrega AND OutcomeCode = 'TRANSFUSED')
            THROW 51242, 'La unidad ya fue reportada como transfundida.', 1;
        DECLARE @nuevo table (Uid uniqueidentifier);
        INSERT req.UnitOutcome (DeliveryUnitId, SourceOutcomeUid, OutcomeCode, ReportedAtUtc, ReportedByUid, SourceModuleCode, PayloadHash)
        OUTPUT inserted.OutcomeUid INTO @nuevo
        VALUES (@unidadEntrega, @origen, 'TRANSFUSED', @informado, @actor, @modulo, @hash);
        SELECT @uid = Uid FROM @nuevo;
        COMMIT TRANSACTION;
        SELECT @uid AS Uid, 0 AS Codigo;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
