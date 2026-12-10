USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE OR ALTER PROCEDURE wh.SaveWarehouseDraft
    @borrador uniqueidentifier,
    @area uniqueidentifier,
    @prioridad varchar(12),
    @peticion nvarchar(max),
    @partidas nvarchar(max),
    @actor uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @borrador IS NULL OR @borrador = '00000000-0000-0000-0000-000000000000'
        OR @area IS NULL OR @area = '00000000-0000-0000-0000-000000000000'
        OR @actor IS NULL OR @actor = '00000000-0000-0000-0000-000000000000'
        OR @prioridad IS NULL OR @prioridad NOT IN ('NORMAL','URGENTE')
        OR ISNULL(ISJSON(@peticion),0) <> 1 OR ISNULL(ISJSON(@partidas),0) <> 1
        THROW 51330, 'Datos de borrador inválidos.', 1;

    DECLARE @lineas table (Clave varchar(80) NULL, Cantidad int NULL, UnidadBase varchar(20) NULL);
    INSERT @lineas (Clave, Cantidad, UnidadBase)
    SELECT clave, cantidad, unidadBase FROM OPENJSON(@partidas)
        WITH (clave varchar(80), cantidad int, unidadBase varchar(20));
    IF (SELECT COUNT(*) FROM @lineas) NOT BETWEEN 1 AND 50
        OR EXISTS (SELECT 1 FROM @lineas WHERE NULLIF(LTRIM(RTRIM(Clave)), '') IS NULL OR LEN(Clave) > 30
            OR Cantidad IS NULL OR Cantidad <= 0 OR NULLIF(LTRIM(RTRIM(UnidadBase)), '') IS NULL)
        OR EXISTS (SELECT Clave FROM @lineas GROUP BY Clave HAVING COUNT(*) > 1)
        THROW 51330, 'Partidas de borrador inválidas.', 1;
    IF ISNULL(TRY_CONVERT(uniqueidentifier, JSON_VALUE(@peticion,'$.borradorId')), '00000000-0000-0000-0000-000000000000') <> @borrador
        OR ISNULL(TRY_CONVERT(uniqueidentifier, JSON_VALUE(@peticion,'$.areaSolicitanteId')), '00000000-0000-0000-0000-000000000000') <> @area
        OR ISNULL(JSON_VALUE(@peticion,'$.moduloOrigen'),'') <> 'BS'
        OR ISNULL(JSON_VALUE(@peticion,'$.prioridad'),'') <> @prioridad
        OR EXISTS (SELECT Clave, Cantidad FROM @lineas EXCEPT
            SELECT clave, cantidad FROM OPENJSON(@peticion,'$.partidas') WITH (clave varchar(80), cantidad int))
        OR EXISTS (SELECT clave, cantidad FROM OPENJSON(@peticion,'$.partidas') WITH (clave varchar(80), cantidad int)
            EXCEPT SELECT Clave, Cantidad FROM @lineas)
        OR (SELECT COUNT(*) FROM OPENJSON(@peticion,'$.partidas')) <> (SELECT COUNT(*) FROM @lineas)
        THROW 51330, 'La petición no coincide con el borrador.', 1;

    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @id bigint, @estado varchar(24);
        SELECT @id = WarehouseRequisitionId, @estado = Status FROM wh.WarehouseRequisition WITH (UPDLOCK,HOLDLOCK)
            WHERE DraftUid = @borrador;
        IF @id IS NOT NULL AND @estado <> 'DRAFT'
            THROW 51331, 'Un borrador confirmado no puede modificarse.', 1;
        IF @id IS NULL
        BEGIN
            INSERT wh.WarehouseRequisition (DraftUid, OfficialAreaUid, OriginModuleCode, Priority,
                PayloadHash, PayloadJson, Status, CreatedByUid)
            VALUES (@borrador, @area, 'BS', @prioridad,
                HASHBYTES('SHA2_256', CONVERT(varbinary(max), @peticion)), @peticion, 'DRAFT', @actor);
            SET @id = SCOPE_IDENTITY();
        END
        ELSE
        BEGIN
            UPDATE wh.WarehouseRequisition SET OfficialAreaUid = @area, Priority = @prioridad,
                PayloadHash = HASHBYTES('SHA2_256', CONVERT(varbinary(max), @peticion)), PayloadJson = @peticion
            WHERE WarehouseRequisitionId = @id;
            DELETE wh.WarehouseRequisitionLine WHERE WarehouseRequisitionId = @id;
        END;
        INSERT wh.WarehouseRequisitionLine (WarehouseRequisitionId, WarehouseItemKey, Quantity, BaseUnitCode)
        SELECT @id, Clave, Cantidad, UnidadBase FROM @lineas;
        INSERT audit.AuditEvent (ActorUid, ActionCode, EntityType, EntityUid, OccurredAtUtc, OutcomeCode)
        VALUES (@actor, 'WAREHOUSE_DRAFT_SAVED', 'WarehouseRequisition', @borrador, SYSUTCDATETIME(), 'RECORDED');
        COMMIT TRANSACTION;
        SELECT @borrador AS BorradorUid;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
GRANT EXECUTE ON OBJECT::wh.SaveWarehouseDraft TO BancoSangreApplicationRole;
GO
CREATE OR ALTER PROCEDURE wh.PrepareWarehouseSend
    @borrador uniqueidentifier,
    @actor uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @borrador IS NULL OR @borrador = '00000000-0000-0000-0000-000000000000'
        OR @actor IS NULL OR @actor = '00000000-0000-0000-0000-000000000000'
        THROW 51330, 'Identificadores inválidos.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @id bigint, @estado varchar(24), @json nvarchar(max), @hash binary(32);
        SELECT @id=WarehouseRequisitionId, @estado=Status, @json=PayloadJson, @hash=PayloadHash
            FROM wh.WarehouseRequisition WITH (UPDLOCK,HOLDLOCK) WHERE DraftUid=@borrador;
        IF @id IS NULL THROW 51332, 'Borrador inexistente.', 1;
        IF @estado NOT IN ('DRAFT','PENDING_CONFIRMATION','REGISTERED','REQUIRES_REVIEW')
            OR @hash <> HASHBYTES('SHA2_256', CONVERT(varbinary(max), @json))
            THROW 51331, 'La requisición no admite confirmación o su petición cambió.', 1;
        IF @estado='REGISTERED' AND NOT EXISTS (SELECT 1 FROM wh.WarehouseRequisition
            WHERE WarehouseRequisitionId=@id AND WarehouseUid IS NOT NULL
                AND NULLIF(LTRIM(RTRIM(WarehouseFolio)),N'') IS NOT NULL)
            THROW 51331, 'La requisición registrada no tiene un acuse completo.', 1;
        IF @estado = 'DRAFT'
        BEGIN
            UPDATE wh.WarehouseRequisition SET Status='PENDING_CONFIRMATION',
                ConfirmedByUid=@actor, ConfirmedAtUtc=SYSUTCDATETIME()
                WHERE WarehouseRequisitionId=@id;
            INSERT audit.AuditEvent (ActorUid, ActionCode, EntityType, EntityUid, OccurredAtUtc, OutcomeCode)
                VALUES (@actor, 'WAREHOUSE_SEND_CONFIRMED', 'WarehouseRequisition', @borrador, SYSUTCDATETIME(), 'RECORDED');
        END;
        COMMIT TRANSACTION;
        SELECT DraftUid, Status, PayloadJson, WarehouseUid, WarehouseFolio
            FROM wh.WarehouseRequisition WHERE WarehouseRequisitionId=@id;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE wh.RecordWarehouseSendResult
    @borrador uniqueidentifier,
    @estado varchar(24),
    @almacenUid uniqueidentifier = NULL,
    @folio nvarchar(60) = NULL,
    @http int = NULL,
    @actor uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @borrador IS NULL OR @borrador='00000000-0000-0000-0000-000000000000'
        OR @actor IS NULL OR @actor='00000000-0000-0000-0000-000000000000' OR @estado IS NULL
        OR @estado NOT IN ('PENDING_CONFIRMATION','REGISTERED','REQUIRES_REVIEW')
        OR (@http IS NOT NULL AND @http NOT BETWEEN 100 AND 599)
        OR (@estado='REGISTERED' AND (@almacenUid IS NULL
            OR @almacenUid='00000000-0000-0000-0000-000000000000' OR NULLIF(LTRIM(RTRIM(@folio)),N'') IS NULL))
        OR (@estado <> 'REGISTERED' AND (@almacenUid IS NOT NULL OR @folio IS NOT NULL))
        THROW 51330, 'Resultado de envío inválido.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @id bigint, @actual varchar(24), @previo uniqueidentifier, @folioPrevio nvarchar(60);
        SELECT @id=WarehouseRequisitionId, @actual=Status, @previo=WarehouseUid, @folioPrevio=WarehouseFolio
            FROM wh.WarehouseRequisition WITH (UPDLOCK,HOLDLOCK) WHERE DraftUid=@borrador;
        IF @id IS NULL THROW 51332, 'Borrador inexistente.', 1;
        IF @actual NOT IN ('PENDING_CONFIRMATION','REGISTERED','REQUIRES_REVIEW')
            THROW 51331, 'La requisición aún no fue confirmada.', 1;
        IF @actual='REGISTERED' AND (@previo IS NULL OR NULLIF(LTRIM(RTRIM(@folioPrevio)),N'') IS NULL)
            THROW 51331, 'La requisición registrada no tiene un acuse completo.', 1;
        IF @actual='REGISTERED' AND @estado='REGISTERED'
            AND (@previo <> @almacenUid OR @folioPrevio COLLATE Latin1_General_100_BIN2 <> @folio COLLATE Latin1_General_100_BIN2)
            THROW 51331, 'El acuse recibido no coincide con el registro anterior.', 1;
        IF @actual='PENDING_CONFIRMATION'
        BEGIN
            UPDATE wh.WarehouseRequisition SET Status=@estado, WarehouseUid=@almacenUid, WarehouseFolio=@folio,
                LastHttpStatus=@http, LastFailureCode=CASE @estado WHEN 'REQUIRES_REVIEW' THEN 'REVIEW_REQUIRED'
                    WHEN 'PENDING_CONFIRMATION' THEN 'UNCONFIRMED' ELSE NULL END
            WHERE WarehouseRequisitionId=@id;
            INSERT audit.AuditEvent (ActorUid, ActionCode, EntityType, EntityUid, OccurredAtUtc, OutcomeCode)
                VALUES (@actor, 'WAREHOUSE_SEND_RESULT', 'WarehouseRequisition', @borrador, SYSUTCDATETIME(), @estado);
        END;
        ELSE IF @actual='REQUIRES_REVIEW' AND @estado='REGISTERED'
        BEGIN
            IF @previo IS NOT NULL AND (@previo <> @almacenUid
                OR @folioPrevio COLLATE Latin1_General_100_BIN2 <> @folio COLLATE Latin1_General_100_BIN2)
                THROW 51331, 'El acuse recibido no coincide con el registrado para revisión.', 1;
            IF @previo IS NULL
            BEGIN
                UPDATE wh.WarehouseRequisition SET WarehouseUid=@almacenUid, WarehouseFolio=@folio, LastHttpStatus=@http
                    WHERE WarehouseRequisitionId=@id;
                INSERT audit.AuditEvent (ActorUid, ActionCode, EntityType, EntityUid, OccurredAtUtc, OutcomeCode)
                    VALUES (@actor, 'WAREHOUSE_LATE_RECEIPT', 'WarehouseRequisition', @borrador, SYSUTCDATETIME(), 'REQUIRES_REVIEW');
            END;
        END;
        COMMIT TRANSACTION;
        SELECT DraftUid, Status, WarehouseUid, WarehouseFolio FROM wh.WarehouseRequisition WHERE WarehouseRequisitionId=@id;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
GRANT EXECUTE ON OBJECT::wh.PrepareWarehouseSend TO BancoSangreApplicationRole;
GRANT EXECUTE ON OBJECT::wh.RecordWarehouseSendResult TO BancoSangreApplicationRole;
GO
