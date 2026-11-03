# Scholarship Loan Servicing — notes for Claude

- Specs live in `docs/`. They are the source of truth. Update the doc before changing code that contradicts it.
- Open business decisions: `docs/07-open-questions.md`. Don't build on top of a 🔴 question that hasn't been answered. Ask instead.
- Stack: .NET 9, EF Core 9 (SQL Server), ASP.NET Core Web API, Blazor Server, xUnit. Same as HELMS-Modern (`C:\neldevsrc\HELMS-Modern`).
- Money is `decimal(19,2)` and rates are `decimal(9,6)`. Never use float/double.
- Interest: simple daily, actual/actual (365 or 366 in leap years). Payments apply interest → late fees → principal.
- NextPaymentDueDate drives all late actions. Advancing it uses payment + PartialPaymentAmount against the scheduled payment and OnTimePaymentPercent. PartialPaymentAmount is only a counter; money is never held. Due days are 1–28 only. See "Due date rules" in docs/02-data-model.md.
- Dev database: server `helmsdev02` (the FQDN doesn't resolve; SQL Server 2016), database ScholarshipLoanServicing, Windows integrated security. Never commit passwords.
- Schema changes: edit entity + its IEntityTypeConfiguration in src/Sls.Infrastructure/Configurations, then `dotnet ef migrations add` (see README). Review the generated SQL (`dotnet ef migrations script`) before `database update`.
- sqlcmd needs `-I` (QUOTED_IDENTIFIER ON) to write to tables that have filtered indexes.
- Dev-only sample data lives in DevDataSeeder, never in migrations. Only the SYSTEM user (id 1) is seeded by migration.
- Letters are filled from staff-made PDF form templates (PDFsharp). Emails use MailKit and one shared SMTP server.
- Person has an account number. Loan has a loan number. Letters print both plus the role code (B/C/R).
- Never log or display unmasked SSN, driver license or bank account numbers.
- All field-level permission checks go through `IFieldPermissionService` / `PermissionSet`. `PermissionGuard` (a save interceptor) enforces them on every save; hiding fields on a page is only for convenience. SYSTEM (user 1) is exempt.
- Interceptor order is fixed in `AddSlsInfrastructure`: guard → stamp → audit log. Services used by interceptors must not take `IDbContextFactory` in their constructor (circular dependency → stack overflow); resolve it lazily.
- Hosting target is Google Cloud (Cloud Run, Cloud SQL for SQL Server, Secret Manager, Cloud KMS). Sign-in is Entra ID; `Authentication:Mode=Development` only on dev machines.
- Blazor pages run interactive server without prerender; inject `ICurrentUser` (CircuitUser) for the signed-in user.
- The user is new to software development. Explain decisions in plain language and ask before making business-rule assumptions.
