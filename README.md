# Scholarship Loan Servicing System

A system that **services** scholarship-to-loan accounts that were **originated on another system**.
The recipient gets a scholarship with requirements attached. If they don't meet those requirements,
the scholarship becomes a loan that can accrue interest. This system receives those loans through an
API, then tracks balances, interest, payment terms and payments, and gives staff a website to
look up and maintain the accounts.

## Documents

| # | File | What it covers |
|---|------|----------------|
| 1 | [docs/01-requirements.md](docs/01-requirements.md) | Business requirements: what the system must do |
| 2 | [docs/02-data-model.md](docs/02-data-model.md) | Every table and column, with data types |
| 3 | [docs/03-security-and-permissions.md](docs/03-security-and-permissions.md) | Active Directory login and field-by-field N / I / U permissions |
| 4 | [docs/04-loan-load-api.md](docs/04-loan-load-api.md) | The API the originating system uses to send loans |
| 5 | [docs/05-website-pages.md](docs/05-website-pages.md) | One page per table, and how permissions control each field |
| 6 | [docs/06-architecture.md](docs/06-architecture.md) | Technology stack and how the solution is organized |
| 7 | [docs/07-open-questions.md](docs/07-open-questions.md) | **Decisions needed from the business before or during the build** |
| 8 | [docs/08-roadmap.md](docs/08-roadmap.md) | Build phases, in order |

## Running it (developers)

Needs the .NET 9 SDK, and network access to `helmsdev02` with your Windows login.

```powershell
cd C:\neldevsrc\ScholarshipLoanServicing
dotnet tool restore                      # installs the EF Core command-line tool for this repo
dotnet build
dotnet test                              # unit tests

$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet ef database update -p src/Sls.Infrastructure -s src/Sls.Api      # create/upgrade the tables
dotnet run --project src/Sls.Api -- --seed-dev-data                      # sample lender, programs, admin user (dev only)
dotnet run --project src/Sls.Api                                         # then browse to https://localhost:7180/swagger
```

Run the website (signs you in as your Windows account, which the dev seed data made an administrator):

```powershell
dotnet run --project src/Sls.Web --launch-profile https             # then browse to https://localhost:7238
```

Being an administrator doesn't give you any field permissions, and administrators can't change their own.
So the seed data also adds a second, development-only administrator, `DEV\second-admin`. To give yourself access:

```powershell
dotnet run --project src/Sls.Web --launch-profile https-second-admin   # signs you in as DEV\second-admin
```

Open **Users**, select your own account, apply a template or set fields, and select **Save permissions**.
Stop the site (Ctrl+C) and start it again with `--launch-profile https` to be yourself.
If you seeded before this account existed, run `--seed-dev-data` again: it adds just this account.

### Nightly interest job

Its own program (`src/Jobs/Sls.Jobs.Accrual`), installed and scheduled on its own. It charges each active
loan's daily interest up to the as-of date (default: yesterday, US Central time) and prints a report.

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
dotnet run --project src/Jobs/Sls.Jobs.Accrual -- --dry-run              # work it out, save nothing
dotnet run --project src/Jobs/Sls.Jobs.Accrual                           # charge through yesterday
dotnet run --project src/Jobs/Sls.Jobs.Accrual -- --as-of 2026-11-30     # charge through a given day
```

Running it twice charges nothing extra, and a missed night is caught up by the next run. Exit code 1 means
some loans failed; they're listed at the end of the report and will be caught up on a later run.

### Loan Load API

The API needs the **SSN matching key** (see [03-security-and-permissions.md](docs/03-security-and-permissions.md)).
On a new machine, create one once. It's stored in your Windows profile, never in the repo, and the website
reads the same one:

```powershell
$b = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
dotnet user-secrets set "Security:SsnHmacKey" ([Convert]::ToBase64String($b)) --project src/Sls.Api
```

Everyone using the **same database** must use the **same key**, or people already loaded won't be matched by
SSN. Ask whoever set up `helmsdev02` for it rather than making a new one.

Calling systems sign in with an API key:

```powershell
dotnet run --project src/Sls.Api -- --create-api-key "Origination system" --agency TXHEF   # prints the key once
dotnet run --project src/Sls.Api -- --list-api-keys
dotnet run --project src/Sls.Api -- --deactivate-api-key "Origination system"
```

To try it: start the API, open https://localhost:7180/swagger, select **Authorize**, paste a key, and send
[docs/samples/loan-load-sample.json](docs/samples/loan-load-sample.json) to `POST /api/v1/loan-loads`. Send it
again and both loans come back as `DUPLICATE`. The sample SSNs start with 9, which is never issued.

`dotnet test` includes integration tests that build a throwaway database on SQL Server LocalDB. If LocalDB
has never been used on your machine, run `sqllocaldb create MSSQLLocalDB -s` once.

After changing an entity or a configuration class, add a migration:

```powershell
dotnet ef migrations add <ShortName> -p src/Sls.Infrastructure -s src/Sls.Api -o Migrations
```

The **?** help bubbles on the website come from [db/field-help.sql](db/field-help.sql). Edit the text there,
then load it (safe to run again; it makes the table match the script exactly):

```powershell
sqlcmd -S helmsdev02 -d ScholarshipLoanServicing -E -I -i db/field-help.sql
```

Reload the page to see the change (the site re-reads the text at most every 5 minutes).

To look at the data, open SQL Server Management Studio, connect to `helmsdev02` with Windows
Authentication, and expand **Databases → ScholarshipLoanServicing → Tables**.

### Letting others try it (Windows sign-in, test data only)

The normal profiles use development sign-in, which makes every visitor *you*, so they refuse anyone not on
your computer. To share a test copy on the Nelnet network, use Windows sign-in, which signs each person in
with their own Windows account:

1. **Add each person on the Users page by their Windows name**, e.g. `US\rgraham` (not `rgraham@nelnet.net`:
   Windows sign-in only knows the `US\` name). Give them permissions and click **Save permissions**.
2. **Open the port** (once, in an administrator PowerShell):
   ```powershell
   New-NetFirewallRule -DisplayName "Scholarship Loan Servicing (test)" -Direction Inbound -Protocol TCP -LocalPort 7238 -Action Allow -Profile Domain
   ```
3. **Start it:** `dotnet run --project src/Sls.Web --launch-profile https-network`. Others open
   `https://rmt-540829l:7238` (the short machine name, so their browser treats it as an intranet site and signs
   them in without asking).
4. **Certificate:** the development certificate is only for `localhost`, so others will get a security warning.
   To fix it, get a certificate for `rmt-540829l` from Nelnet's internal certificate authority, install it in
   your personal certificate store, and point Kestrel at it in user secrets:
   ```powershell
   dotnet user-secrets set "Kestrel:Certificates:Default:Subject" "rmt-540829l" --project src/Sls.Web
   dotnet user-secrets set "Kestrel:Certificates:Default:Store" "My" --project src/Sls.Web
   dotnet user-secrets set "Kestrel:Certificates:Default:Location" "CurrentUser" --project src/Sls.Web
   ```

It only runs while your computer has it open. Encrypted values (SSNs, bank numbers) use the key ring in your
Windows profile, so another server, such as helmsdev02, can't read them unless that key ring and the
`Security:SsnHmacKey` secret are moved there securely. Never load real borrower data into a shared test copy
(Q-53).

## How we proceed

1. **Review these documents.** Correct anything I got wrong. The most important file is
   [07-open-questions.md](docs/07-open-questions.md). Answer what you can and mark the rest "unknown".
2. **Lock the data model** ([02-data-model.md](docs/02-data-model.md)). Changing tables later is the most
   expensive kind of change, so get this right first.
3. **Build in phases** ([08-roadmap.md](docs/08-roadmap.md)). Each phase produces something you can run
   and check before the next one starts.
4. **Keep these documents current.** When a decision changes, update the document first, then the code.
