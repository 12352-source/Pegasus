# 06 — Architecture

Same stack as HELMS-Modern, so the team works with tools it already knows.

| Layer | Choice | Why |
|-------|--------|-----|
| Language / runtime | C# on .NET 9 | Matches HELMS-Modern |
| Database | SQL Server. Dev: server `helmsdev02` (SQL Server 2016), databases `ScholarshipLoanServicing_Dev` (development) and `ScholarshipLoanServicing` (UAT, used by the test site), Windows login (no password in config). Production: **Amazon RDS for SQL Server** on AWS | Nelnet standard. RDS runs SQL Server 2016–2022, so nothing changes in the code |
| Sensitive data encryption | AES-256 in the application, with the key held in **AWS KMS** | SQL Server's Always Encrypted can't use a cloud key service directly, so the application encrypts SSN, license and bank numbers itself before they reach the database. Until Phase 9, `ISensitiveDataProtector` uses ASP.NET Core Data Protection (dev and test data only). ✅ (2026-11-03) Its keys are in the `DataProtectionKeys` table, encrypted with the key ring certificate, so the developer's PC and the helmsdev02 test copy share them ([02](02-data-model.md#dataprotectionkeys--2026-11-03)). Without `DataProtection:CertificateThumbprint` set, a developer's PC falls back to keys in their Windows profile |
| PDF letters | PDFsharp (MIT license) | Fills named PDF form fields and flattens them. Avoids iText, whose AGPL license would need a paid commercial licence here |
| Email | MailKit (MIT license) | Microsoft's recommended SMTP library for .NET |
| Data access | Entity Framework Core 9, code-first migrations | Tables are defined in C#. Migrations are kept in source control |
| API | ASP.NET Core Web API + OpenAPI (Swagger) | Used by the Loan Load API and the website |
| Website | Blazor Server (ASP.NET Core) | Internal app. Supports Windows/AD sign-in. One page per table is a natural fit |
| Auth | ✅ Microsoft Entra ID (OpenID Connect, Microsoft.Identity.Web). Development sign-in on developer machines | Works from any cloud. Windows authentication isn't available on AWS containers |
| Hosting | ✅ **AWS** (Q-20, chosen 2026-11-17). Proposed (Q-145): **ECS Fargate or App Runner** (containers) for the website and API, **ECS scheduled tasks + EventBridge Scheduler** for the nightly and monthly jobs, **Secrets Manager** for passwords | Both support the WebSocket connection Blazor Server uses. Use *sticky sessions* and at least 1 running instance. Detailed design in Phase 9 |
| Test copy ✅ (2026-11-03) | The website on **helmsdev02**, as a Windows service (`SlsTestSite`), at `https://helmsdev02:7238`, with Windows sign-in and environment `Test` | A stopgap until AWS, for others to try the site. It uses the **same database as development** (test data only, Q-53), so a migration applied from a developer's PC changes it at once: reinstall the test copy after every migration. It carries its own .NET, so the server needs nothing installed. Setup in the README |
| Tests | xUnit | Unit tests for interest, payment application and permissions. Integration tests for the API |

## Solution layout

```
ScholarshipLoanServicing/
  docs/                         ← these documents
  src/
    Sls.Domain/                 ← entities, code lists, business rules (no database code)      [Phase 1 ✅]
    Sls.Infrastructure/         ← EF Core DbContext, table configuration, migrations, stamping [Phase 1 ✅]
    Sls.Application/            ← permissions (Phase 2 ✅); reference data services + History (Phase 3 ✅); later: load loans, post payment, accrue interest
    Sls.Api/                    ← Loan Load API (API keys, batch log) [Phase 4 ✅]; startup project for migrations
    Jobs/                       ← one console program per scheduled job, each installed on its own:
      Sls.Jobs.Accrual/         ←   nightly interest [Phase 6 ✅]
      Sls.Jobs.EndOfDay/        ←   at the business day cutoff: balance snapshot and cash/non-cash check [Phase 6a]
      Sls.Jobs.Delinquency/     ←   nightly days past due and late-schedule actions [Phase 7]
      Sls.Jobs.Deferment/       ←   nightly pending repayment terms and start of repayment for deferred loans [Phase 6j]
      Sls.Jobs.CreditReporting/ ←   monthly snapshot and Metro 2 file [Phase 8]
    Sls.Web/                    ← Blazor Server website: sign-in, Users, Permission templates [Phase 2 ✅];
                                  Lenders, Loan Programs, Variable Rates [Phase 3 ✅]; People, Loans, Payment Terms [Phase 5 ✅]
  tests/
    Sls.Domain.Tests/  Sls.Application.Tests/   ← unit tests
    Sls.Integration.Tests/      ← real database tests on a throwaway LocalDB database (never helmsdev02)
  ScholarshipLoanServicing.sln
```

## Key design points

- **Permission checks live in one service** (`IFieldPermissionService`). The API and the website both call
  it, so the rules can't drift apart.
- **Money math lives in the Domain project** and is covered by unit tests with worked examples the business
  signs off on.
- **Permission checks happen on every save** (`PermissionGuard`, an EF Core save interceptor). The website hides
  and locks fields too, but that's only for convenience; the save-time check is what enforces the rules.
  Audit rows are written in the same database transaction as the change they describe.
- **Scheduled jobs** run as separate scheduled container tasks, started by EventBridge Scheduler (✅ 2026-12-01, Q-169: **one** heartbeat schedule every minute reads the job schedule from the database, which the Job Schedule page edits, and starts an ECS task per due job, so the page needs no cloud API). They don't run inside the
  website, because the host can stop idle website instances. ✅ **Each job is its own .NET console program**
  (e.g. `dotnet run --project src/Jobs/Sls.Jobs.Accrual -- [--as-of <date>] [--dry-run]`), built into its own
  container and set up as its own scheduled task. Changing one job means testing and installing only
  that job. They are not SQL stored procedures: payment posting needs the same interest calculation, so it lives
  once, in the Domain project, with its unit tests. Connection strings come from configuration (Secrets Manager
  on AWS), never source code.
- **What a change affects.** The website, the API and each job are separate installs. They share the core
  projects (Domain, Infrastructure, Application). A change inside one program needs only that program retested
  and reinstalled; a change to a core project needs every program that uses the changed part retested and
  reinstalled, or that program keeps running the old rule. Each change's notes list the programs it affects.
  - *Nightly interest accrual:* processes each active loan from `LastAccrualDate` up to the as-of date, using
    actual/actual day counts (365 or 366 days in the year). Each day is charged at that day's rate (Q-11). One
    `LoanDailyInterest` row per loan per day (Q-60). Safe to rerun: a day already charged is never charged again,
    and a missed night is caught up by the next run. Loans are saved in small batches; one failing loan is logged
    and skipped. Volume is small (Q-23: hundreds, later thousands of loans), so a simple loan-by-loan run is enough.
  - *Nightly delinquency:* recalculates days past due, then creates any late-schedule actions that are due
    (email, call queue entry, letter, late fee).
  - *Monthly credit reporting:* saves each reportable loan's monthly snapshot, builds the 24-month payment
    history profile and writes the Metro 2 file for each lender.
- **Account and loan numbers** come from two SQL Server `SEQUENCE` objects, plus a Luhn check digit.
- **Due date logic** (whole months, partial payment, day 1–28 rule) is one small Domain class covered by
  unit tests built from the worked example in [02](02-data-model.md#due-date-rules).
- **Letters:** load the template PDF, fill each form field by name, flatten it, save it to GeneratedLetter.
- **Emails** are sent over SMTP (MailKit library) using the stored EmailServerSetting. A failed send marks the
  delinquency action `FAILED`, and it's retried the next night.
- **Letters and emails** come from templates. They always print the person's account number, the loan
  number and the person's role code.
- **Audit** is written automatically by an EF Core save interceptor. Developers don't have to remember to add it.
