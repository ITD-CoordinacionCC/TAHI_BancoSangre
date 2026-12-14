USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
BEGIN TRANSACTION;
IF OBJECT_ID(N'req.DeliveryReceipt', N'U') IS NULL
BEGIN
    CREATE TABLE req.DeliveryReceipt
    (
        DeliveryReceiptId bigint IDENTITY NOT NULL CONSTRAINT PK_DeliveryReceipt PRIMARY KEY,
        ReceiptUid uniqueidentifier NOT NULL CONSTRAINT DF_DeliveryReceipt_Uid DEFAULT NEWSEQUENTIALID(),
        DeliveryId bigint NOT NULL CONSTRAINT FK_DeliveryReceipt_Delivery REFERENCES req.Delivery(DeliveryId),
        SourceModuleCode varchar(20) NOT NULL CONSTRAINT FK_DeliveryReceipt_Module REFERENCES cat.HospitalModule(ModuleCode),
        SourceOperationUid uniqueidentifier NOT NULL,
        PayloadHash binary(32) NOT NULL,
        RecordedAtUtc datetime2(3) NOT NULL,
        RecordedByUid uniqueidentifier NOT NULL,
        CONSTRAINT UQ_DeliveryReceipt_Uid UNIQUE (ReceiptUid),
        CONSTRAINT UQ_DeliveryReceipt_Delivery UNIQUE (DeliveryId),
        CONSTRAINT UQ_DeliveryReceipt_Source UNIQUE (SourceModuleCode, SourceOperationUid)
    );
    ALTER TABLE req.Receipt ADD DeliveryReceiptId bigint NULL
        CONSTRAINT FK_Receipt_DeliveryReceipt REFERENCES req.DeliveryReceipt(DeliveryReceiptId);
END;
COMMIT TRANSACTION;
GO
CREATE OR ALTER PROCEDURE req.RecordDeliveryReceiptBatch
    @modulo varchar(20),
    @entrega uniqueidentifier,
    @origen uniqueidentifier,
    @unidades nvarchar(max),
    @observacion nvarchar(500),
    @actor uniqueidentifier,
    @hash binary(32)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @origen IS NULL OR @origen = '00000000-0000-0000-0000-000000000000'
        OR @actor IS NULL OR @actor = '00000000-0000-0000-0000-000000000000'
        OR @hash IS NULL OR COALESCE(ISJSON(@unidades, ARRAY), 0) <> 1
        THROW 51250, 'Datos de recepcion invalidos.', 1;

    DECLARE @entrada table (Uid uniqueidentifier NULL);
    INSERT @entrada SELECT CASE WHEN type = 1 AND LEN(value) = 36 THEN TRY_CONVERT(uniqueidentifier, value) END
        FROM OPENJSON(@unidades);
    IF (SELECT COUNT(*) FROM @entrada) > 50 OR EXISTS (
        SELECT Uid FROM @entrada GROUP BY Uid
        HAVING Uid IS NULL OR Uid = '00000000-0000-0000-0000-000000000000' OR COUNT(*) > 1
    )
        THROW 51250, 'La lista de unidades es invalida.', 1;

    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @entregaId bigint, @estado varchar(20), @uid uniqueidentifier, @idPrevio bigint, @hashPrevio binary(32);
        SELECT @entregaId=e.DeliveryId, @estado=e.Status
        FROM req.Delivery e WITH (UPDLOCK, HOLDLOCK)
        JOIN req.HospitalRequest r ON r.HospitalRequestId=e.HospitalRequestId
        WHERE e.DeliveryUid=@entrega AND r.SourceModuleCode=@modulo;
        IF @entregaId IS NULL THROW 51251, 'Entrega inexistente para el modulo.', 1;

        SELECT @uid=ReceiptUid, @idPrevio=DeliveryId, @hashPrevio=PayloadHash
        FROM req.DeliveryReceipt WITH (UPDLOCK, HOLDLOCK)
        WHERE SourceModuleCode=@modulo AND SourceOperationUid=@origen;
        IF @uid IS NOT NULL
        BEGIN
            IF @idPrevio <> @entregaId OR @hashPrevio <> @hash
                THROW 51252, 'El UID de operacion se registro con otros datos.', 1;
            COMMIT TRANSACTION;
            SELECT @uid AS RecepcionUid, CONVERT(bit, 0) AS Creada;
            RETURN;
        END;
        IF @estado <> 'ISSUED' OR EXISTS (
            SELECT 1 FROM req.Receipt r JOIN req.DeliveryUnit du ON du.DeliveryUnitId=r.DeliveryUnitId
            WHERE du.DeliveryId=@entregaId
        )
            THROW 51252, 'La entrega esta cerrada o ya tiene recepciones.', 1;

        DECLARE @detalle table (DeliveryUnitId bigint PRIMARY KEY, UnitUid uniqueidentifier NOT NULL);
        INSERT @detalle SELECT du.DeliveryUnitId, u.UnitUid FROM req.DeliveryUnit du
            JOIN inv.BloodUnit u ON u.BloodUnitId=du.BloodUnitId WHERE du.DeliveryId=@entregaId;
        IF NOT EXISTS (SELECT 1 FROM @detalle) OR EXISTS (
            SELECT Uid FROM @entrada EXCEPT SELECT UnitUid FROM @detalle
        )
            THROW 51251, 'La entrega no contiene todas las unidades indicadas.', 1;
        DECLARE @faltantes bit = CASE WHEN
            (SELECT COUNT(*) FROM @entrada) < (SELECT COUNT(*) FROM @detalle) THEN 1 ELSE 0 END;
        IF @faltantes=1 AND NULLIF(LTRIM(RTRIM(@observacion)), N'') IS NULL
            THROW 51250, 'Registra una observacion cuando falten unidades.', 1;

        DECLARE @ahora datetime2(3)=SYSUTCDATETIME();
        DECLARE @nuevo table (Id bigint, Uid uniqueidentifier);
        INSERT req.DeliveryReceipt (DeliveryId, SourceModuleCode, SourceOperationUid, PayloadHash, RecordedAtUtc, RecordedByUid)
        OUTPUT inserted.DeliveryReceiptId, inserted.ReceiptUid INTO @nuevo
        VALUES (@entregaId, @modulo, @origen, @hash, @ahora, @actor);
        INSERT req.Receipt (DeliveryUnitId, SourceReceiptUid, ReceivedAtUtc, ReceivedByUid, ResultCode, Notes, DeliveryReceiptId)
        SELECT d.DeliveryUnitId, NEWID(), @ahora, @actor,
            CASE WHEN e.Uid IS NULL THEN 'MISSING' ELSE 'RECEIVED' END, @observacion, n.Id
        FROM @detalle d LEFT JOIN @entrada e ON e.Uid=d.UnitUid CROSS JOIN @nuevo n;
        UPDATE req.Delivery SET Status=CASE WHEN @faltantes=1 THEN 'PARTIAL_RECEIPT' ELSE 'RECEIVED' END
        WHERE DeliveryId=@entregaId;
        COMMIT TRANSACTION;
        SELECT Uid AS RecepcionUid, CONVERT(bit, 1) AS Creada FROM @nuevo;
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
GRANT EXECUTE ON OBJECT::req.RecordDeliveryReceiptBatch TO BancoSangreApplicationRole;
DENY INSERT, UPDATE, DELETE ON OBJECT::req.DeliveryReceipt TO BancoSangreApplicationRole;
GO
