-- DCC decision fields. Apply manually before the new Worker/App; never run by backfill.
-- APN expiry is not a bid deadline. The explicit backfill repairs old dates from source evidence.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO
IF COL_LENGTH('opportunities.Opportunities', 'PostingDescription') IS NULL
    ALTER TABLE opportunities.Opportunities ADD PostingDescription nvarchar(max) NULL;
IF COL_LENGTH('opportunities.Opportunities', 'EstimatedValueText') IS NULL
    ALTER TABLE opportunities.Opportunities ADD EstimatedValueText nvarchar(200) NULL;
IF COL_LENGTH('opportunities.Opportunities', 'DeliveryModel') IS NULL
    ALTER TABLE opportunities.Opportunities ADD DeliveryModel nvarchar(100) NULL;
IF COL_LENGTH('opportunities.Opportunities', 'SecurityLevel') IS NULL
    ALTER TABLE opportunities.Opportunities ADD SecurityLevel nvarchar(100) NULL;
IF COL_LENGTH('opportunities.Opportunities', 'ConsultantRoute') IS NULL
    ALTER TABLE opportunities.Opportunities ADD ConsultantRoute nvarchar(40) NULL;
IF COL_LENGTH('opportunities.Opportunities', 'IsAdvanceNotice') IS NULL
    ALTER TABLE opportunities.Opportunities ADD IsAdvanceNotice bit NOT NULL
        CONSTRAINT DF_Opportunities_IsAdvanceNotice DEFAULT (0);
IF COL_LENGTH('opportunities.Opportunities', 'NoticeExpiryUtc') IS NULL
    ALTER TABLE opportunities.Opportunities ADD NoticeExpiryUtc datetimeoffset NULL;
IF COL_LENGTH('opportunities.Opportunities', 'AnticipatedPostingText') IS NULL
    ALTER TABLE opportunities.Opportunities ADD AnticipatedPostingText nvarchar(200) NULL;
-- Multi-region DCC postings can name more than one province.
IF COL_LENGTH('opportunities.Opportunities', 'ProjectProvince') < 100
    ALTER TABLE opportunities.Opportunities ALTER COLUMN ProjectProvince nvarchar(50) NULL;
GO
-- Disabled until the Worker containing SourceType 24 is deployed.
IF NOT EXISTS (SELECT 1 FROM opportunities.OpportunitySources WHERE Name=N'DCC_Awards')
    INSERT opportunities.OpportunitySources
        (Id, Name, SourceType, BaseUrl, IsEnabled, CrawlDelaySeconds, RequestTimeoutSeconds,
         CreatedAtUtc, UpdatedAtUtc, IsHistorical, QuartzManaged)
    VALUES (NEWID(), N'DCC_Awards', 24,
        N'https://dccmft.dcc-cdc.gc.ca/?u=contracts_public&p=public&path=/Recently_Awarded_Contracts.pdf',
        0, 86400, 120, sysdatetimeoffset(), sysdatetimeoffset(), 0, 0);
GO
