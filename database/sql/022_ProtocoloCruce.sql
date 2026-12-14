USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
-- Las llamadas de demostración conservan el contrato anterior omitiendo @protocolo.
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
    IF @estado IN ('CANCELLED','REJECTED','FULFILLED','CORRECTION_REQUIRED')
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

    IF @accion <> 'CERRAR' AND EXISTS (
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
        IF EXISTS (SELECT 1 FROM req.UnitReservation WHERE BloodUnitId = @id AND Status = 'ACTIVE')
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
