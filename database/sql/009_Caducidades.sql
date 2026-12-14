USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE OR ALTER PROCEDURE inv.ExpireBloodUnits
    @operador uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET ANSI_PADDING ON;
    SET ANSI_WARNINGS ON;
    SET ARITHABORT ON;
    SET CONCAT_NULL_YIELDS_NULL ON;
    SET NUMERIC_ROUNDABORT OFF;
    IF @operador IS NULL OR @operador = '00000000-0000-0000-0000-000000000000'
        THROW 51220, 'Identifica la cuenta del proceso de caducidad.', 1;
    DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
    DECLARE @vencidas table (Id bigint PRIMARY KEY, Uid uniqueidentifier);
    BEGIN TRANSACTION;
    ;WITH candidatas AS (
        SELECT TOP (100) BloodUnitId, UnitUid, Status FROM inv.BloodUnit WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK)
        WHERE Status IN ('AVAILABLE','PENDING_TESTS') AND ExpiresAtUtc <= @ahora
        ORDER BY ExpiresAtUtc, UnitUid
    )
    UPDATE candidatas SET Status = 'EXPIRED'
    OUTPUT inserted.BloodUnitId, inserted.UnitUid INTO @vencidas;
    UPDATE r SET Status = 'EXPIRED', ReleasedAtUtc = @ahora, ReleasedByUid = @operador
    FROM req.UnitReservation r JOIN @vencidas u ON u.Id = r.BloodUnitId
    WHERE r.Status = 'ACTIVE';
    INSERT audit.AuditEvent (ActorUid, ActionCode, EntityType, EntityUid, OccurredAtUtc, OutcomeCode)
    SELECT @operador, 'UNIT_EXPIRED', 'BloodUnit', Uid, @ahora, 'EXPIRED' FROM @vencidas;
    COMMIT TRANSACTION;
    SELECT COUNT(*) AS UnidadesVencidas FROM @vencidas;
END;
GO
IF DATABASE_PRINCIPAL_ID(N'BancoSangreExpirationJobRole') IS NULL
    CREATE ROLE BancoSangreExpirationJobRole AUTHORIZATION dbo;
GRANT EXECUTE ON OBJECT::inv.ExpireBloodUnits TO BancoSangreExpirationJobRole;
GO
