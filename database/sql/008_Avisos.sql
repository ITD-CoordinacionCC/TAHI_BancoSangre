USE [BancoSangreDb];
GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'intg.InventoryRevision', N'U') IS NULL
BEGIN
    CREATE TABLE intg.InventoryRevision
    (
        Id tinyint NOT NULL CONSTRAINT PK_InventoryRevision PRIMARY KEY CHECK (Id = 1),
        Revision bigint NOT NULL
    );
    INSERT intg.InventoryRevision (Id, Revision) VALUES (1, 0);
END;
GO
CREATE OR ALTER TRIGGER inv.TR_BloodUnit_InventoryRevision ON inv.BloodUnit AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    IF ROWCOUNT_BIG() = 0 RETURN;
    SET NOCOUNT ON;
    UPDATE intg.InventoryRevision SET Revision += 1 WHERE Id = 1;
END;
GO
CREATE OR ALTER TRIGGER inv.TR_UnitBlock_InventoryRevision ON inv.UnitBlock AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    IF ROWCOUNT_BIG() = 0 RETURN;
    SET NOCOUNT ON;
    UPDATE intg.InventoryRevision SET Revision += 1 WHERE Id = 1;
END;
GO
CREATE OR ALTER TRIGGER req.TR_UnitReservation_InventoryRevision ON req.UnitReservation AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    IF ROWCOUNT_BIG() = 0 RETURN;
    SET NOCOUNT ON;
    UPDATE intg.InventoryRevision SET Revision += 1 WHERE Id = 1;
END;
GO
