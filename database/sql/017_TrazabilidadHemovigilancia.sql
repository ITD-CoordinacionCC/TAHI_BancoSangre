USE [BancoSangreDb];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF COL_LENGTH(N'req.HemovigilanceReport', N'DeliveryId') IS NULL
    ALTER TABLE req.HemovigilanceReport ADD DeliveryId bigint NULL
        CONSTRAINT FK_HemovigilanceReport_Delivery REFERENCES req.Delivery(DeliveryId);
IF COL_LENGTH(N'req.HemovigilanceReport', N'ReportedByUid') IS NULL
    ALTER TABLE req.HemovigilanceReport ADD ReportedByUid uniqueidentifier NULL;
COMMIT TRANSACTION;
GO
