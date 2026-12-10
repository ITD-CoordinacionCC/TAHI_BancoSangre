USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'req.ReturnRequest', N'ReceivedAtUtc') IS NULL
    ALTER TABLE req.ReturnRequest ADD ReceivedAtUtc datetime2(3) NULL, ReceivedByUid uniqueidentifier NULL,
        ReceiptOperationUid uniqueidentifier NULL, ObservedCondition nvarchar(500) NULL;
GO
CREATE OR ALTER VIEW inv.vw_EligibleBloodUnit
AS
SELECT u.BloodUnitId, u.UnitUid, u.ComponentCode, u.ABOGroup, u.RhD, u.ExpiresAtUtc
FROM inv.BloodUnit u
JOIN inv.StorageLocation l ON l.StorageLocationId = u.CurrentLocationId AND l.IsActive = 1
JOIN cat.ComponentType c ON c.ComponentCode = u.ComponentCode AND c.IsActive = 1
JOIN cat.PreservationPolicy p ON p.PreservationPolicyId = u.PreservationPolicyId
WHERE u.Status = 'AVAILABLE' AND u.BloodGroupVerifiedAtUtc IS NOT NULL AND u.ExpiresAtUtc > SYSUTCDATETIME()
    AND p.EffectiveFromUtc <= SYSUTCDATETIME() AND (p.EffectiveToUtc IS NULL OR p.EffectiveToUtc > SYSUTCDATETIME())
    AND NOT EXISTS (SELECT 1 FROM inv.UnitBlock b WHERE b.BloodUnitId = u.BloodUnitId AND b.ReleasedAtUtc IS NULL)
    AND NOT EXISTS (SELECT 1 FROM req.DeliveryUnit du JOIN req.ReturnRequest r ON r.DeliveryUnitId = du.DeliveryUnitId
        WHERE du.BloodUnitId = u.BloodUnitId AND r.Status IN ('REQUESTED', 'RECEIVED_FOR_REVIEW'));
GO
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
            IF EXISTS (SELECT 1 FROM req.ReturnRequest WHERE DeliveryUnitId = @unidadEntrega AND Status IN ('REQUESTED','RECEIVED_FOR_REVIEW','ACCEPTED','DISPOSED'))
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
        IF @estado = 'RECEIVED_FOR_REVIEW' AND @previa = @operacion AND @responsable = @operador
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
GRANT EXECUTE ON OBJECT::req.RequestUnitReturn TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::req.ReceiveUnitReturn TO BancoSangreApplicationRole;
GO
