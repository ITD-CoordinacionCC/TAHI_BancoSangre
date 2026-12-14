USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'req.RequestCancellation', N'SourceModuleCode') IS NULL
    ALTER TABLE req.RequestCancellation ADD SourceModuleCode varchar(20) NULL, SourceCancellationUid uniqueidentifier NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'req.RequestCancellation') AND name = N'UX_RequestCancellation_Source')
    CREATE UNIQUE INDEX UX_RequestCancellation_Source ON req.RequestCancellation(SourceModuleCode, SourceCancellationUid)
        WHERE SourceCancellationUid IS NOT NULL;
GO
CREATE OR ALTER PROCEDURE req.CancelSupplyRequest
    @modulo varchar(20), @solicitud uniqueidentifier, @origen uniqueidentifier,
    @motivo nvarchar(500), @operador uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET ANSI_PADDING ON;
    SET ANSI_WARNINGS ON;
    SET ARITHABORT ON;
    SET CONCAT_NULL_YIELDS_NULL ON;
    SET NUMERIC_ROUNDABORT OFF;
    IF @origen IS NULL OR @origen = '00000000-0000-0000-0000-000000000000'
        OR @operador IS NULL OR @operador = '00000000-0000-0000-0000-000000000000'
        OR @motivo IS NULL OR LEN(LTRIM(RTRIM(@motivo))) = 0
        THROW 51203, 'Datos de cancelación incompletos.', 1;
    BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @id bigint, @estado varchar(24), @anterior bigint, @motivoAnterior nvarchar(500),
        @linea bigint, @cantidad int, @entregadas int, @cancelacion bigint, @ahora datetime2(3) = SYSUTCDATETIME();
    SELECT @anterior = HospitalRequestId, @motivoAnterior = Reason
    FROM req.RequestCancellation WITH (UPDLOCK, HOLDLOCK, INDEX(UX_RequestCancellation_Source))
    WHERE SourceModuleCode = @modulo AND SourceCancellationUid = @origen;
    SELECT @id = HospitalRequestId, @estado = Status FROM req.HospitalRequest WITH (UPDLOCK, HOLDLOCK)
    WHERE RequestUid = @solicitud AND SourceModuleCode = @modulo;
    IF @id IS NULL THROW 51201, 'Folio inexistente.', 1;
    IF @anterior IS NOT NULL
    BEGIN
        IF @anterior <> @id OR @motivoAnterior COLLATE Latin1_General_100_BIN2 <> @motivo COLLATE Latin1_General_100_BIN2
            THROW 51203, 'El UID de cancelación ya se utilizó con otros datos.', 1;
        COMMIT TRANSACTION;
        SELECT * FROM req.vw_RequestBalance WHERE RequestUid = @solicitud;
        RETURN;
    END;
    IF @estado IN ('CANCELLED', 'REJECTED', 'FULFILLED')
        THROW 51203, 'La solicitud no tiene saldo cancelable.', 1;
    IF (SELECT COUNT(*) FROM req.HospitalRequestLine WHERE HospitalRequestId = @id) <> 1
        THROW 51203, 'La solicitud debe tener una partida.', 1;
    SELECT @linea = HospitalRequestLineId, @cantidad = RequestedQuantity FROM req.HospitalRequestLine WHERE HospitalRequestId = @id;
    SELECT @entregadas = COUNT(*) FROM req.DeliveryUnit u JOIN req.Delivery d ON d.DeliveryId = u.DeliveryId
    WHERE u.HospitalRequestLineId = @linea AND d.Status <> 'CANCELLED';
    IF @entregadas >= @cantidad THROW 51203, 'La solicitud ya fue entregada por completo.', 1;
    INSERT req.RequestCancellation (HospitalRequestId, Reason, RequestedAtUtc, RequestedByUid, SourceModuleCode, SourceCancellationUid)
    VALUES (@id, @motivo, @ahora, @operador, @modulo, @origen);
    SET @cancelacion = SCOPE_IDENTITY();
    INSERT req.RequestCancellationLine (RequestCancellationId, HospitalRequestLineId, CancelledQuantity)
    VALUES (@cancelacion, @linea, @cantidad - @entregadas);
    UPDATE req.UnitReservation SET Status = 'RELEASED', ReleasedAtUtc = @ahora, ReleasedByUid = @operador
    WHERE HospitalRequestLineId = @linea AND Status = 'ACTIVE';
    UPDATE req.HospitalRequestLine SET LineStatus = 'CANCELLED' WHERE HospitalRequestLineId = @linea;
    UPDATE req.HospitalRequest SET Status = 'CANCELLED' WHERE HospitalRequestId = @id;
    INSERT req.RequestStatusHistory (HospitalRequestId, PreviousStatus, NewStatus, ChangedAtUtc, ChangedByUid, Reason)
    VALUES (@id, @estado, 'CANCELLED', @ahora, @operador, @motivo);
    COMMIT TRANSACTION;
    SELECT * FROM req.vw_RequestBalance WHERE RequestUid = @solicitud;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
GRANT EXECUTE ON OBJECT::req.CancelSupplyRequest TO BancoSangreApplicationRole;
GO
