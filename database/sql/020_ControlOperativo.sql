USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF COL_LENGTH(N'inv.RefrigerationEquipment',N'TemperatureFreshMinutes') IS NULL
    ALTER TABLE inv.RefrigerationEquipment ADD TemperatureFreshMinutes int NOT NULL
        CONSTRAINT DF_Equipment_TemperatureFreshMinutes DEFAULT (15)
        CONSTRAINT CK_Equipment_TemperatureFreshMinutes CHECK (TemperatureFreshMinutes BETWEEN 1 AND 1440);
GO
IF OBJECT_ID(N'audit.OperationalReceipt', N'U') IS NULL
BEGIN
    CREATE TABLE audit.OperationalReceipt (
        OperationUid uniqueidentifier NOT NULL PRIMARY KEY,
        ActionCode varchar(40) NOT NULL,
        EntityUid uniqueidentifier NOT NULL,
        ActorUid uniqueidentifier NOT NULL,
        PayloadHash binary(32) NOT NULL,
        RecordedAtUtc datetime2(3) NOT NULL DEFAULT SYSUTCDATETIME(),
        ResultJson nvarchar(max) NULL
    );
END;
GO
CREATE OR ALTER PROCEDURE audit.RegisterOperationalReceipt
    @op uniqueidentifier, @accion varchar(40), @entidad uniqueidentifier, @actor uniqueidentifier,
    @datos nvarchar(max), @repetido bit OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @hash binary(32) = HASHBYTES('SHA2_256', @datos);
    SET @repetido = 0;
    IF EXISTS (SELECT 1 FROM audit.OperationalReceipt WITH (UPDLOCK,HOLDLOCK) WHERE OperationUid=@op)
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM audit.OperationalReceipt WHERE OperationUid=@op AND ActionCode=@accion
            AND EntityUid=@entidad AND ActorUid=@actor AND PayloadHash=@hash)
            THROW 51409, 'Operación reutilizada con datos distintos.', 1;
        SET @repetido = 1;
        RETURN;
    END;
    INSERT audit.OperationalReceipt (OperationUid,ActionCode,EntityUid,ActorUid,PayloadHash)
    VALUES (@op,@accion,@entidad,@actor,@hash);
END;
GO
CREATE OR ALTER PROCEDURE inv.TransferBloodUnit
    @unidad uniqueidentifier, @origen uniqueidentifier, @destino uniqueidentifier,
    @op uniqueidentifier, @actor uniqueidentifier, @motivo nvarchar(500)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @repetido bit, @id bigint, @actual int, @llegada int, @tipo varchar(30), @politica int,
        @estado varchar(24), @vence datetime2(3), @ahora datetime2(3)=SYSUTCDATETIME();
    DECLARE @datos nvarchar(max)=(SELECT @origen AS origen,@destino AS destino,@motivo AS motivo FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    BEGIN TRY
    BEGIN TRANSACTION;
    EXEC audit.RegisterOperationalReceipt @op,'TRANSFER_UNIT',@unidad,@actor,@datos,@repetido OUTPUT;
    IF @repetido=0
    BEGIN
        SELECT @id=BloodUnitId,@actual=CurrentLocationId,@estado=Status,@vence=ExpiresAtUtc,@politica=PreservationPolicyId
        FROM inv.BloodUnit WITH (UPDLOCK,HOLDLOCK) WHERE UnitUid=@unidad;
        IF @id IS NULL THROW 51404, 'Unidad inexistente.', 1;
        SELECT @llegada=StorageLocationId,@tipo=LocationType FROM inv.StorageLocation WHERE LocationUid=@destino AND IsActive=1;
        IF @llegada IS NULL THROW 51404, 'Destino inexistente o inactivo.', 1;
        IF @actual IS NULL OR @llegada=@actual OR NOT EXISTS(SELECT 1 FROM inv.StorageLocation WHERE StorageLocationId=@actual AND LocationUid=@origen)
            THROW 51409, 'El origen ya no coincide con el registro.', 1;
        IF @estado NOT IN ('AVAILABLE','PENDING_TESTS') OR @vence<=@ahora
            OR EXISTS(SELECT 1 FROM req.UnitReservation WHERE BloodUnitId=@id AND Status='ACTIVE')
            OR EXISTS(SELECT 1 FROM inv.UnitBlock WHERE BloodUnitId=@id AND ReleasedAtUtc IS NULL)
            THROW 51409, 'La unidad no puede trasladarse.', 1;
        IF @tipo IN ('TRANSIT','QUARANTINE') OR NOT EXISTS (
            SELECT 1 FROM inv.RefrigerationEquipment e
            CROSS APPLY (SELECT TOP (1) t.TemperatureCelsius,t.MeasuredAtUtc
                FROM inv.TemperatureReading t WHERE t.EquipmentId=e.EquipmentId
                ORDER BY t.MeasuredAtUtc DESC,t.TemperatureReadingId DESC) lectura
            JOIN cat.PreservationPolicy p ON p.PreservationPolicyId=@politica
            WHERE e.StorageLocationId=@llegada AND e.IsActive=1 AND e.OperationalStatus='OPERATIONAL'
                AND lectura.MeasuredAtUtc BETWEEN DATEADD(minute,-e.TemperatureFreshMinutes,@ahora) AND @ahora
                AND lectura.TemperatureCelsius BETWEEN p.MinimumCelsius AND p.MaximumCelsius
                AND p.EffectiveFromUtc<=@ahora AND (p.EffectiveToUtc IS NULL OR p.EffectiveToUtc>@ahora))
            THROW 51409, 'El destino no acredita las condiciones de conservación.', 1;
        UPDATE inv.BloodUnit SET CurrentLocationId=@llegada WHERE BloodUnitId=@id;
        INSERT inv.UnitMovement(BloodUnitId,FromLocationId,ToLocationId,MovementType,MovedAtUtc,PerformedByUid,Reason)
        VALUES(@id,@actual,@llegada,'TRANSFERRED',@ahora,@actor,@motivo);
    END;
    COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE inv.DiscardBloodUnit
    @unidad uniqueidentifier, @op uniqueidentifier, @actor uniqueidentifier, @motivo nvarchar(500), @destino nvarchar(120)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @repetido bit, @id bigint, @ubicacion int, @estado varchar(24), @folio uniqueidentifier,
        @ahora datetime2(3)=SYSUTCDATETIME();
    DECLARE @datos nvarchar(max)=(SELECT @motivo AS motivo,@destino AS destino FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    BEGIN TRY
    BEGIN TRANSACTION;
    EXEC audit.RegisterOperationalReceipt @op,'DISCARD_UNIT',@unidad,@actor,@datos,@repetido OUTPUT;
    IF @repetido=0
    BEGIN
        SELECT @id=BloodUnitId,@ubicacion=CurrentLocationId,@estado=Status FROM inv.BloodUnit WITH(UPDLOCK,HOLDLOCK) WHERE UnitUid=@unidad;
        IF @id IS NULL THROW 51404, 'Unidad inexistente.', 1;
        SELECT @folio=r.RequestUid FROM req.UnitReservation u JOIN req.HospitalRequestLine l ON l.HospitalRequestLineId=u.HospitalRequestLineId
            JOIN req.HospitalRequest r ON r.HospitalRequestId=l.HospitalRequestId WHERE u.BloodUnitId=@id AND u.Status='ACTIVE';
        IF @folio IS NOT NULL
        BEGIN
            DECLARE @mensaje nvarchar(200)=CONCAT(N'La unidad está reservada para SOL-',LOWER(REPLACE(CONVERT(varchar(36),@folio),'-','')),N'.');
            THROW 51412, @mensaje, 1;
        END;
        IF @ubicacion IS NULL OR @estado NOT IN ('PENDING_TESTS','AVAILABLE','EXPIRED')
            THROW 51409, 'El estado actual no admite una baja de inventario.', 1;
        UPDATE inv.BloodUnit SET Status='DISCARDED' WHERE BloodUnitId=@id;
        INSERT inv.UnitMovement(BloodUnitId,FromLocationId,ToLocationId,MovementType,MovedAtUtc,PerformedByUid,Reason)
        VALUES(@id,@ubicacion,@ubicacion,'DISCARDED',@ahora,@actor,@motivo);
        UPDATE audit.OperationalReceipt SET ResultJson=(SELECT @destino AS destino FOR JSON PATH, WITHOUT_ARRAY_WRAPPER) WHERE OperationUid=@op;
    END;
    COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE inv.ReconcileBloodInventory
    @ubicacion uniqueidentifier, @op uniqueidentifier, @actor uniqueidentifier, @observadas nvarchar(max), @motivo nvarchar(500)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @repetido bit, @id int, @respuesta nvarchar(max);
    DECLARE @datos nvarchar(max)=(SELECT JSON_QUERY(@observadas) AS observadas,@motivo AS motivo FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    BEGIN TRY
    BEGIN TRANSACTION;
    EXEC audit.RegisterOperationalReceipt @op,'RECONCILE_INVENTORY',@ubicacion,@actor,@datos,@repetido OUTPUT;
    IF @repetido=0
    BEGIN
        SELECT @id=StorageLocationId FROM inv.StorageLocation WHERE LocationUid=@ubicacion AND IsActive=1;
        IF @id IS NULL THROW 51404, 'Ubicación inexistente o inactiva.', 1;
        DECLARE @registradas TABLE(Uid uniqueidentifier PRIMARY KEY);
        INSERT @registradas SELECT UnitUid FROM inv.BloodUnit WITH(UPDLOCK,HOLDLOCK)
            WHERE CurrentLocationId=@id AND Status IN ('PENDING_TESTS','AVAILABLE','EXPIRED');
        DECLARE @fisicas TABLE(Uid uniqueidentifier PRIMARY KEY);
        INSERT @fisicas SELECT CONVERT(uniqueidentifier,[value]) FROM OPENJSON(@observadas);
        SELECT @respuesta=(SELECT @op AS operacionUid,@ubicacion AS ubicacionUid,@motivo AS motivo,JSON_QUERY(@observadas) AS observadas,
            JSON_QUERY(COALESCE((SELECT CONCAT('[',STRING_AGG(CONVERT(nvarchar(max),CONCAT('"',Uid,'"')),',') WITHIN GROUP(ORDER BY Uid),']')
                FROM @registradas r WHERE NOT EXISTS(SELECT 1 FROM @fisicas f WHERE f.Uid=r.Uid)), '[]')) AS faltantes,
            JSON_QUERY(COALESCE((SELECT CONCAT('[',STRING_AGG(CONVERT(nvarchar(max),CONCAT('"',Uid,'"')),',') WITHIN GROUP(ORDER BY Uid),']')
                FROM @fisicas f WHERE NOT EXISTS(SELECT 1 FROM @registradas r WHERE r.Uid=f.Uid)), '[]')) AS sobrantes
            FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        UPDATE audit.OperationalReceipt SET ResultJson=@respuesta WHERE OperationUid=@op;
    END;
    ELSE SELECT @respuesta=ResultJson FROM audit.OperationalReceipt WHERE OperationUid=@op;
    COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
    SELECT @respuesta;
END;
GO
CREATE OR ALTER PROCEDURE inv.ListExpiryAlerts @ahora datetime2(3), @hasta datetime2(3)
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @resultado nvarchar(max);
    SET @resultado=(SELECT UnitUid AS unidadUid,ComponentCode AS componente,
        CASE WHEN ExpiresAtUtc<=@ahora THEN 'VENCIDA' ELSE 'PROXIMA_A_VENCER' END AS estado,
        TODATETIMEOFFSET(ExpiresAtUtc,'+00:00') AS caducidadUtc
    FROM inv.BloodUnit
    WHERE Status IN ('AVAILABLE','PENDING_TESTS','EXPIRED') AND ExpiresAtUtc<=@hasta
    ORDER BY ExpiresAtUtc,UnitUid FOR JSON PATH);
    SELECT @resultado;
END;
GO
CREATE OR ALTER PROCEDURE inv.TraceBloodUnit @unidad uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT EXISTS(SELECT 1 FROM inv.BloodUnit WHERE UnitUid=@unidad) THROW 51404,'Unidad inexistente.',1;
    DECLARE @resultado nvarchar(max);
    SET @resultado=(SELECT u.UnitUid AS unidadUid,d.DonationUid AS donacionUid,u.Status AS estado,
        JSON_QUERY((SELECT m.MovementType AS tipo,TODATETIMEOFFSET(m.MovedAtUtc,'+00:00') AS fechaUtc,m.PerformedByUid AS responsableUid,
            o.LocationUid AS origenUid,l.LocationUid AS destinoUid,
            COALESCE(b.ResultJson,m.Reason) AS motivo
            FROM inv.UnitMovement m JOIN inv.StorageLocation l ON l.StorageLocationId=m.ToLocationId
            LEFT JOIN inv.StorageLocation o ON o.StorageLocationId=m.FromLocationId
            OUTER APPLY(SELECT TOP (1) CONCAT(m.Reason,N' | Destino: ',JSON_VALUE(ResultJson,'$.destino')) AS ResultJson
                FROM audit.OperationalReceipt a WHERE a.ActionCode='DISCARD_UNIT' AND a.EntityUid=u.UnitUid
                    AND m.MovementType='DISCARDED' AND a.ResultJson IS NOT NULL ORDER BY a.RecordedAtUtc DESC) b
            WHERE m.BloodUnitId=u.BloodUnitId ORDER BY m.MovedAtUtc,m.UnitMovementId FOR JSON PATH)) AS movimientos,
        JSON_QUERY((SELECT dl.DeliveryUid AS entregaUid,CONCAT('ENT-',LOWER(REPLACE(CONVERT(varchar(36),dl.DeliveryUid),'-',''))) AS folio,
            COALESCE(oc.OutcomeCode,rt.Status,dl.Status) AS destino,
            TODATETIMEOFFSET(COALESCE(oc.ReportedAtUtc,rt.ResolvedAtUtc,rt.ReceivedAtUtc,dl.DeliveredAtUtc),'+00:00') AS fechaUtc
            FROM req.DeliveryUnit du JOIN req.Delivery dl ON dl.DeliveryId=du.DeliveryId AND dl.Status<>'CANCELLED'
            OUTER APPLY(SELECT TOP (1) OutcomeCode,ReportedAtUtc FROM req.UnitOutcome WHERE DeliveryUnitId=du.DeliveryUnitId
                ORDER BY ReportedAtUtc DESC,UnitOutcomeId DESC) oc
            OUTER APPLY(SELECT TOP (1) Status,ResolvedAtUtc,ReceivedAtUtc FROM req.ReturnRequest WHERE DeliveryUnitId=du.DeliveryUnitId
                AND ReceivedAtUtc IS NOT NULL ORDER BY ReceivedAtUtc DESC,ReturnRequestId DESC) rt
            WHERE du.BloodUnitId=u.BloodUnitId ORDER BY dl.DeliveredAtUtc,dl.DeliveryId FOR JSON PATH)) AS destinos
    FROM inv.BloodUnit u LEFT JOIN don.Donation d ON d.DonationId=u.DonationId
    WHERE u.UnitUid=@unidad FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    SELECT @resultado;
END;
GO
GRANT EXECUTE ON OBJECT::inv.TransferBloodUnit TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::inv.DiscardBloodUnit TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::inv.ReconcileBloodInventory TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::inv.ListExpiryAlerts TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::inv.TraceBloodUnit TO BancoSangreApplicationRole;
GO
