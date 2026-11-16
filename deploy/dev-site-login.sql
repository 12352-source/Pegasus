-- Lets the helmsdev02 dev site's service account (a Windows virtual account, no password) read and write the
-- Scholarship Loan Servicing DEV database (ScholarshipLoanServicing_Dev). Nothing more: migrations are applied from a developer's PC.
-- Run by install-test-site.ps1 -Target Dev, or by hand in SQL Server Management Studio on helmsdev02. Safe to run again.
IF SUSER_ID(N'NT SERVICE\SlsDevSite') IS NULL
    CREATE LOGIN [NT SERVICE\SlsDevSite] FROM WINDOWS;
GO
USE [ScholarshipLoanServicing_Dev];
GO
IF DATABASE_PRINCIPAL_ID(N'NT SERVICE\SlsDevSite') IS NULL
    CREATE USER [NT SERVICE\SlsDevSite] FOR LOGIN [NT SERVICE\SlsDevSite];
ALTER ROLE db_datareader ADD MEMBER [NT SERVICE\SlsDevSite];
ALTER ROLE db_datawriter ADD MEMBER [NT SERVICE\SlsDevSite];
-- Account and loan numbers come from SEQUENCE objects, which need UPDATE permission.
GRANT UPDATE ON SCHEMA::dbo TO [NT SERVICE\SlsDevSite];
GO
