USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
BEGIN TRANSACTION;
IF COL_LENGTH(N'req.Receipt', N'ReceiptUid') IS NULL
BEGIN
    ALTER TABLE req.Receipt ADD ReceiptUid uniqueidentifier NOT NULL
        CONSTRAINT DF_Receipt_Uid DEFAULT (NEWSEQUENTIALID());
    EXEC(N'ALTER TABLE req.Receipt ADD CONSTRAINT UQ_Receipt_Uid UNIQUE (ReceiptUid)');
END;
COMMIT TRANSACTION;
GO
CREATE OR ALTER PROCEDURE req.RecordDeliveryReceipt
    @modulo varchar(20),
    @entrega uniqueidentifier,
    @unidad uniqueidentifier,
    @origen uniqueidentifier,
    @resultado varchar(24),
    @notas nvarchar(500),
    @actor uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @origen IS NULL OR @origen = '00000000-0000-0000-0000-000000000000'
        OR @actor IS NULL OR @actor = '00000000-0000-0000-0000-000000000000'
        OR @resultado IS NULL OR @resultado NOT IN ('RECEIVED','DAMAGED','MISSING','OTHER')
        OR (@resultado <> 'RECEIVED' AND NULLIF(LTRIM(RTRIM(@notas)), N'') IS NULL)
        THROW 51250, 'Datos de recepción inválidos.', 1;

    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @entregaId bigint, @unidadEntregada bigint, @estado varchar(20),
            @previaUnidad bigint, @previoResultado varchar(24), @previasNotas nvarchar(500), @uid uniqueidentifier;
        SELECT @entregaId = e.DeliveryId, @estado = e.Status
        FROM req.Delivery e WITH (UPDLOCK, HOLDLOCK)
        JOIN req.HospitalRequest r ON r.HospitalRequestId = e.HospitalRequestId
        WHERE e.DeliveryUid = @entrega AND r.SourceModuleCode = @modulo;
        IF @entregaId IS NULL THROW 51251, 'Entrega inexistente para el módulo.', 1;

        SELECT @unidadEntregada = du.DeliveryUnitId FROM req.DeliveryUnit du
        JOIN inv.BloodUnit u ON u.BloodUnitId = du.BloodUnitId
        WHERE du.DeliveryId = @entregaId AND u.UnitUid = @unidad;
        IF @unidadEntregada IS NULL THROW 51251, 'Unidad inexistente en la entrega.', 1;

        SELECT @uid = ReceiptUid, @previaUnidad = DeliveryUnitId, @previoResultado = ResultCode, @previasNotas = Notes
        FROM req.Receipt WITH (UPDLOCK, HOLDLOCK) WHERE SourceReceiptUid = @origen;
        IF @uid IS NOT NULL
        BEGIN
            IF @previaUnidad <> @unidadEntregada OR @previoResultado <> @resultado
                OR COALESCE(@previasNotas, N'') COLLATE Latin1_General_100_BIN2
                    <> COALESCE(@notas, N'') COLLATE Latin1_General_100_BIN2
                THROW 51252, 'La operación ya se registró con otros datos.', 1;
            COMMIT TRANSACTION;
            SELECT @uid AS RecepcionUid, CONVERT(bit, 0) AS Creada;
            RETURN;
        END;

        IF @estado NOT IN ('ISSUED','PARTIAL_RECEIPT')
            OR EXISTS (SELECT 1 FROM req.Receipt WHERE DeliveryUnitId = @unidadEntregada)
            THROW 51252, 'La unidad ya tiene recepción o la entrega está cerrada.', 1;

        DECLARE @nueva table (Uid uniqueidentifier);
        INSERT req.Receipt (DeliveryUnitId, SourceReceiptUid, ReceivedAtUtc, ReceivedByUid, ResultCode, Notes)
        OUTPUT inserted.ReceiptUid INTO @nueva
        VALUES (@unidadEntregada, @origen, SYSUTCDATETIME(), @actor, @resultado, @notas);
        UPDATE req.Delivery
        SET Status = CASE WHEN EXISTS (
            SELECT 1 FROM req.DeliveryUnit du
            LEFT JOIN req.Receipt r ON r.DeliveryUnitId = du.DeliveryUnitId AND r.ResultCode = 'RECEIVED'
            WHERE du.DeliveryId = @entregaId AND r.ReceiptId IS NULL
        ) THEN 'PARTIAL_RECEIPT' ELSE 'RECEIVED' END
        WHERE DeliveryId = @entregaId;

        COMMIT TRANSACTION;
        SELECT Uid AS RecepcionUid, CONVERT(bit, 1) AS Creada FROM @nueva;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
GRANT EXECUTE ON OBJECT::req.RecordDeliveryReceipt TO BancoSangreApplicationRole;
DENY INSERT, UPDATE, DELETE ON OBJECT::req.Receipt TO BancoSangreApplicationRole;
GO
