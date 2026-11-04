-- Lets the scheduled jobs on helmsdev02 read and write the Pegasus (ScholarshipLoanServicing) database. Task
-- Scheduler runs them as the computer's SYSTEM account. Nothing more: migrations are applied from a developer's PC.
-- Run by install-jobs.ps1, or by hand in SQL Server Management Studio on helmsdev02. Safe to run again.
IF SUSER_ID(N'NT AUTHORITY\SYSTEM') IS NULL
    CREATE LOGIN [NT AUTHORITY\SYSTEM] FROM WINDOWS;
GO
USE [ScholarshipLoanServicing];
GO
IF DATABASE_PRINCIPAL_ID(N'NT AUTHORITY\SYSTEM') IS NULL
    CREATE USER [NT AUTHORITY\SYSTEM] FOR LOGIN [NT AUTHORITY\SYSTEM];
ALTER ROLE db_datareader ADD MEMBER [NT AUTHORITY\SYSTEM];
ALTER ROLE db_datawriter ADD MEMBER [NT AUTHORITY\SYSTEM];
GO
