-- Lets the helmsdev02 test site's service account (a Windows virtual account, no password) read and write the
-- Scholarship Loan Servicing database. Nothing more: migrations are applied from a developer's PC.
-- Run by install-test-site.ps1, or by hand in SQL Server Management Studio on helmsdev02. Safe to run again.
IF SUSER_ID(N'NT SERVICE\SlsTestSite') IS NULL
    CREATE LOGIN [NT SERVICE\SlsTestSite] FROM WINDOWS;
GO
USE [ScholarshipLoanServicing];
GO
IF DATABASE_PRINCIPAL_ID(N'NT SERVICE\SlsTestSite') IS NULL
    CREATE USER [NT SERVICE\SlsTestSite] FOR LOGIN [NT SERVICE\SlsTestSite];
ALTER ROLE db_datareader ADD MEMBER [NT SERVICE\SlsTestSite];
ALTER ROLE db_datawriter ADD MEMBER [NT SERVICE\SlsTestSite];
-- Account and loan numbers come from SEQUENCE objects, which need UPDATE permission.
GRANT UPDATE ON SCHEMA::dbo TO [NT SERVICE\SlsTestSite];
GO
