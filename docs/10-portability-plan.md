# Portability plan: second database provider and cloud-neutral hosting

Status: **investigated 2026-11-12. Part B steps 1 and 2 started 2026-11-17** (Dockerfile and `.dockerignore`, environment-variable settings documented in the README, key ring certificate from a .pfx file or base64 setting, and `IPrintFileStore` for the print folders; the S3 store, a KMS adapter and the first real container build are still to do). Part A is not started. Nothing here changes the current build (SQL Server; the hosting target is now AWS, chosen 2026-11-17, so the Google column below is only for comparison).
Nothing below is a business-rule decision; it is engineering groundwork we can do any time.

## Goals

1. Be able to move between Google Cloud (Cloud Run) and AWS with little work.
2. Optionally support PostgreSQL as a second database provider next to SQL Server.

Goal 1 does **not** need goal 2: SQL Server is a managed service on both clouds (Cloud SQL for SQL Server, Amazon RDS for SQL Server).

## A. Second database provider (PostgreSQL) — changes that are safe on SQL Server today

1. Use double quotes (`"Column"`) instead of brackets in `HasFilter` and `HasComputedColumnSql`. SQL Server accepts them with QUOTED_IDENTIFIER ON, which those features already require.
2. Delete the plain `IS NOT NULL` filters on unique indexes (Billing, Loan source account, LoanLoad, Person SSN, Security AD object id). The SQL Server provider adds that filter itself, and Postgres allows many NULLs in a unique index. The non-unique `DisclosureStatus` filter can go too.
3. Replace `IsRowVersion()` with an app-managed concurrency token (Guid or counter, `IsConcurrencyToken()`, set by the stamp interceptor). Needs one SQL Server migration.
4. Make `SharedKeyRing` provider-neutral (EF Core data-protection store, or a `DbConnection` from the context) instead of `SqlConnection`/`SqlCommand`.
5. Never rely on case-insensitive collation: compare account numbers, loan numbers and names explicitly. Test once on a case-sensitive SQL Server collation.
6. Keep every `DateTime` UTC (Npgsql rejects Unspecified kinds).
7. Keep raw SQL out of application code (none today outside migrations and the key ring).

### Not neutral (provider switch needed)

- The `IsPrimary = 1` partial-index filters (address, phone): `= true` on Postgres.
- **Migrations are per provider.** Two migration projects (`Sls.Migrations.SqlServer`, `Sls.Migrations.Postgres`) on one model; every schema change then needs two migrations. Run the integration tests against both databases.
- A `Database:Provider` setting choosing `UseSqlServer` or `UseNpgsql`; connection strings in Npgsql form; Postgres versions of the `deploy/*.sql` login scripts.
- Test fixture (`DatabaseFixture`) and `tools/UiCheck` currently build LocalDB databases.
- Postgres-only behaviors to test: case-sensitive text, transaction abort after an error inside a transaction (the catch-and-continue loops in billing, disclosures, loan load, billing group assignment).

### Proof step (optional)

A spike on a branch: neutral changes, provider switch, a Postgres migration, the test suite against a local Postgres. Turns the estimate (about a day of code plus fixing surprises) into a measured result.

## B. Cloud-neutral hosting (Cloud Run or AWS)

| Need | Google Cloud | AWS |
|---|---|---|
| Website and API | Cloud Run | ECS Fargate or App Runner |
| Scheduled jobs | Cloud Run Jobs + Cloud Scheduler | ECS scheduled tasks + EventBridge |
| Database | Cloud SQL for SQL Server | RDS for SQL Server |
| Secrets | Secret Manager | Secrets Manager |
| Encryption keys | Cloud KMS | AWS KMS |
| Sign-in | Entra ID | Entra ID |
| Email | SMTP (MailKit) | SMTP (MailKit) |

Work that fixes the Windows/helmsdev02 assumptions once, for either cloud:

1. Dockerfiles (Linux) for the site and the jobs.
2. All configuration from environment variables; the platform fills them from its secret store. App code never calls a cloud secret API.
3. Key protection behind an interface (certificate version for dev, Cloud KMS and AWS KMS adapters). Replaces the Windows certificate store use in `SharedKeyRing` (already planned for Phase 9).
4. `IFileStore` (local folder, Google Cloud Storage, S3) for print folders and generated PDFs; container disk is not durable.
5. Database login becomes a password from the secret store (no Windows integrated security in containers). Windows services, Task Scheduler and `deploy/*.ps1` are replaced by the platform.
6. PDFsharp on Linux needs an explicit font resolver and fonts installed in the image. Test letters early.
7. Log to stdout only.
8. Time zones work on Linux with ICU (`America/Chicago`), which removes the helmsdev02 limitation.

### Suggested order

1. Dockerfile, env-var configuration, stdout logging.
2. `IFileStore` and key-protection interface with local/dev implementations.
3. Run the container locally against the dev SQL Server.
4. Google adapters; then AWS adapters as a small separate job per service.

Steps 1–3 are cloud-neutral and need no cloud account.

## Docs to update when this starts

`docs/02-data-model.md`, `docs/06-architecture.md`, the README and CLAUDE.md name SQL Server and helmsdev02 specifics; update the spec first (per CLAUDE.md), then the code. Add a roadmap entry in `docs/08-roadmap.md` at that time.
