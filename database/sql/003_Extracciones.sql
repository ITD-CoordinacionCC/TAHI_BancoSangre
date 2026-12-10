USE [BancoSangreDb];
GO
SET XACT_ABORT ON;
GO
IF COL_LENGTH(N'don.Donation', N'CollectionDisposition') IS NULL
    ALTER TABLE don.Donation ADD CollectionDisposition nvarchar(500) NULL;
GO
