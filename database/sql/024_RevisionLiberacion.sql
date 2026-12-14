USE [BancoSangreDb];
GO
IF COL_LENGTH(N'inv.UnitReleaseReview', N'ReviewProtocolVersion') IS NULL
BEGIN
    ALTER TABLE inv.UnitReleaseReview ADD ReviewProtocolVersion varchar(40) NULL, AboResultUid uniqueidentifier NULL,
        RhResultUid uniqueidentifier NULL;
END;
GO
CREATE OR ALTER PROCEDURE inv.RecordReleaseReview
    @unidad uniqueidentifier, @revision uniqueidentifier, @actor uniqueidentifier, @abo uniqueidentifier,
    @rh uniqueidentifier, @validaHasta datetime2(3), @referencia nvarchar(200), @protocolo varchar(40),
    @pruebaAbo varchar(40), @pruebaRh varchar(40)
WITH EXECUTE AS OWNER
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
    DECLARE @id bigint, @estado varchar(24), @caducidad datetime2(3), @version binary(8),
        @grupo varchar(40), @factor varchar(40), @ahora datetime2(3);
    SELECT @id = BloodUnitId, @estado = Status, @caducidad = ExpiresAtUtc, @version = RowVersion
    FROM inv.BloodUnit WITH (UPDLOCK, HOLDLOCK) WHERE UnitUid = @unidad;
    IF @id IS NULL THROW 51120, 'Unidad inexistente.', 1;
    IF NULLIF(@protocolo, '') IS NULL OR @protocolo LIKE 'DEMO%' OR NULLIF(LTRIM(RTRIM(@referencia)), N'') IS NULL
        OR @actor IS NULL OR @abo = @rh OR NULLIF(@pruebaAbo, '') IS NULL OR NULLIF(@pruebaRh, '') IS NULL OR @pruebaAbo = @pruebaRh
        THROW 51125, 'Datos de la revisión incompletos.', 1;
    IF EXISTS (SELECT 1 FROM inv.UnitReleaseReview WITH (UPDLOCK, HOLDLOCK) WHERE ReviewUid = @revision)
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM inv.UnitReleaseReview WHERE ReviewUid = @revision AND BloodUnitId = @id AND ApprovedByUid = @actor
            AND AboResultUid = @abo AND RhResultUid = @rh AND ValidUntilUtc = @validaHasta
            AND ApprovalReference COLLATE Latin1_General_100_BIN2 = @referencia COLLATE Latin1_General_100_BIN2
            AND ReviewProtocolVersion = @protocolo)
            THROW 51125, 'El UID de revisión ya se utilizó con otros datos.', 1;
        COMMIT TRANSACTION;
        RETURN;
    END;
    SET @ahora = SYSUTCDATETIME();
    IF @estado <> 'PENDING_TESTS' OR @validaHasta IS NULL OR @validaHasta <= @ahora OR @validaHasta > @caducidad
        OR EXISTS (SELECT 1 FROM inv.UnitBlock WHERE BloodUnitId = @id AND ReleasedAtUtc IS NULL)
        OR EXISTS (SELECT 1 FROM req.UnitReservation WHERE BloodUnitId = @id AND Status = 'ACTIVE')
        THROW 51124, 'La unidad no admite una revisión vigente.', 1;

    DECLARE @resultados table (Uid uniqueidentifier PRIMARY KEY, Codigo varchar(40), Resultado varchar(40));
    INSERT @resultados (Uid, Codigo, Resultado)
    SELECT l.ResultUid, t.TestCode, l.ResultCode
    FROM don.LaboratoryResult l WITH (HOLDLOCK)
    JOIN cat.LaboratoryTestType t ON t.LaboratoryTestTypeId = l.LaboratoryTestTypeId AND t.IsActive = 1
    JOIN don.Sample s WITH (HOLDLOCK) ON s.SampleId = l.SampleId AND s.Status <> 'REJECTED'
    WHERE l.ResultUid IN (@abo, @rh) AND s.BloodUnitId = @id AND l.IsFinal = 1
      AND NOT EXISTS (SELECT 1 FROM don.LaboratoryResult siguiente WITH (HOLDLOCK) WHERE siguiente.SampleId = l.SampleId
          AND siguiente.LaboratoryTestTypeId = l.LaboratoryTestTypeId AND siguiente.LaboratoryResultId > l.LaboratoryResultId);
    SELECT @grupo = Resultado FROM @resultados WHERE Uid = @abo AND Codigo = @pruebaAbo;
    SELECT @factor = Resultado FROM @resultados WHERE Uid = @rh AND Codigo = @pruebaRh;
    IF @grupo IS NULL OR @grupo NOT IN ('A','B','AB','O') OR @factor IS NULL OR @factor NOT IN ('POS','NEG')
        THROW 51124, 'Se requieren resultados esperados y finales de una muestra vinculada a la unidad.', 1;

    SET @ahora = SYSUTCDATETIME();
    IF @validaHasta <= @ahora THROW 51124, 'La vigencia indicada ya terminó.', 1;
    UPDATE inv.BloodUnit SET ABOGroup = @grupo, RhD = @factor, BloodGroupVerifiedAtUtc = @ahora WHERE BloodUnitId = @id;
    SELECT @version = RowVersion FROM inv.BloodUnit WHERE BloodUnitId = @id;
    INSERT inv.UnitReleaseReview (ReviewUid, BloodUnitId, ApprovedUnitVersion, ApprovedByUid, ApprovedAtUtc,
        ValidUntilUtc, ApprovalReference, ReviewProtocolVersion, AboResultUid, RhResultUid)
    VALUES (@revision, @id, @version, @actor, @ahora, @validaHasta, @referencia, @protocolo, @abo, @rh);
    COMMIT TRANSACTION;
END;
GO
GRANT EXECUTE ON OBJECT::inv.RecordReleaseReview TO BancoSangreApplicationRole;
GO
