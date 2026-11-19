-- Lets the scheduled DEV jobs on helmsdev02 read and write the Scholarship Loan Servicing DEV database
-- (ScholarshipLoanServicing_Dev). Task Scheduler runs them as the computer's SYSTEM account. Nothing more: migrations are applied from a
-- developer's PC. Run by install-jobs.ps1 -Target Dev, or by hand in SQL Server Management Studio on helmsdev02. Safe to run again.
IF SUSER_ID(N'NT AUTHORITY\SYSTEM') IS NULL
    CREATE LOGIN [NT AUTHORITY\SYSTEM] FROM WINDOWS;
GO
USE [ScholarshipLoanServicing_Dev];
GO
IF DATABASE_PRINCIPAL_ID(N'NT AUTHORITY\SYSTEM') IS NULL
    CREATE USER [NT AUTHORITY\SYSTEM] FOR LOGIN [NT AUTHORITY\SYSTEM];
ALTER ROLE db_datareader ADD MEMBER [NT AUTHORITY\SYSTEM];
ALTER ROLE db_datawriter ADD MEMBER [NT AUTHORITY\SYSTEM];
GO
