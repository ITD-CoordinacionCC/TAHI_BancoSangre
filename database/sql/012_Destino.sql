USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'req.UnitOutcome', N'SourceModuleCode') IS NULL
    ALTER TABLE req.UnitOutcome ADD SourceModuleCode varchar(20) NULL, PayloadHash binary(32) NULL,
        OutcomeUid uniqueidentifier NOT NULL CONSTRAINT DF_UnitOutcome_Uid DEFAULT (NEWID());
GO
IF EXISTS (SELECT 1 FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID(N'req.UnitOutcome') AND name = N'UQ_UnitOutcome_Source')
    ALTER TABLE req.UnitOutcome DROP CONSTRAINT UQ_UnitOutcome_Source;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'req.UnitOutcome') AND name = N'UX_UnitOutcome_Source')
    CREATE UNIQUE INDEX UX_UnitOutcome_Source ON req.UnitOutcome(SourceModuleCode, SourceOutcomeUid)
        WHERE SourceModuleCode IS NOT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'req.UnitOutcome') AND name = N'UX_UnitOutcome_Uid')
    CREATE UNIQUE INDEX UX_UnitOutcome_Uid ON req.UnitOutcome(OutcomeUid);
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
        DECLARE @unidadEntrega bigint, @uid uniqueidentifier, @previo binary(32), @previaUnidad bigint;
        SELECT @unidadEntrega = du.DeliveryUnitId FROM req.DeliveryUnit du WITH (UPDLOCK, HOLDLOCK)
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
        IF EXISTS (SELECT 1 FROM req.ReturnRequest WHERE DeliveryUnitId = @unidadEntrega AND Status IN ('REQUESTED','RECEIVED_FOR_REVIEW','ACCEPTED','DISPOSED'))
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
GRANT EXECUTE ON OBJECT::req.ReportUnitTransfusion TO BancoSangreApplicationRole;
GO
