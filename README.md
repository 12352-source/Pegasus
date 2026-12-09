# Pegasus (Scholarship Loan Servicing System)

A system that **services** scholarship-to-loan accounts that were **originated on another system**.
The recipient gets a scholarship with requirements attached. If they don't meet those requirements,
the scholarship becomes a loan that can accrue interest. This system receives those loans through an
API, then tracks balances, interest, payment terms and payments, and gives staff a website to
look up and maintain the accounts.

**Pegasus** is the product name people see (page titles, the website header, Swagger, the test service).
Internal names keep the old one on purpose: the `ScholarshipLoanServicing` database, the `Sls.*` projects,
the encryption application name and the key ring certificate subject. Changing the encryption name would
make every encrypted SSN unreadable, and the install scripts look the certificate up by its subject.

## Documents

| # | File | What it covers |
|---|------|----------------|
| 1 | [docs/01-requirements.md](docs/01-requirements.md) | Business requirements: what the system must do |
| 2 | [docs/02-data-model.md](docs/02-data-model.md) | Every table and column, with data types |
| 3 | [docs/03-security-and-permissions.md](docs/03-security-and-permissions.md) | Active Directory login and field-by-field N / I / U permissions |
| 4 | [docs/04-loan-load-api.md](docs/04-loan-load-api.md) | The API the originating system uses to send loans |
| 4a | [docs/api/integration-guide.md](docs/api/integration-guide.md) | **For outside programmers:** a standalone guide to the whole API, with [pegasus-openapi.json](docs/api/pegasus-openapi.json). Update both when the API changes |
| 5 | [docs/05-website-pages.md](docs/05-website-pages.md) | One page per table, and how permissions control each field |
| 6 | [docs/06-architecture.md](docs/06-architecture.md) | Technology stack and how the solution is organized |
| 7 | [docs/07-open-questions.md](docs/07-open-questions.md) | **Decisions needed from the business before or during the build** |
| 8 | [docs/08-roadmap.md](docs/08-roadmap.md) | Build phases, in order |
| 11 | [docs/11-help-assistant.md](docs/11-help-assistant.md) | *Proposed:* a privacy-first help chatbot that answers how-to questions from the staff guides |

## Running it (developers)

Needs the .NET 9 SDK, and network access to `helmsdev02` with your Windows login.

**Two databases on helmsdev02** (since 2026-11-13): `ScholarshipLoanServicing_Dev` is where you develop (the `Development` settings point at it), and `ScholarshipLoanServicing` is **UAT**, the stable copy the test site shows others. See [Dev and UAT databases](#dev-and-uat-databases).

```powershell
cd C:\neldevsrc\ScholarshipLoanServicing
dotnet tool restore                      # installs the EF Core command-line tool for this repo
dotnet build
dotnet test                              # unit tests

$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet ef database update -p src/Sls.Infrastructure -s src/Sls.Api      # create/upgrade the tables
dotnet run --project src/Sls.Api -- --seed-dev-data                      # sample lender, programs, admin user (dev only)
dotnet run --project src/Sls.Api -- --load-sample-loans                  # 25 made-up borrowers, 51 loans (dev only)
dotnet run --project src/Sls.Api -- --load-demo-scenarios               # 3 made-up loans: behind on payments, deferred, and with fees (dev only; see below)
dotnet run --project src/Sls.Api -- --build-loan-timelines --dry-run      # build the Timeline of loans loaded before it existed (once; drop --dry-run to save)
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

**Sample loans.** `--load-sample-loans` loads 25 made-up borrowers with 1 to 4 loans each (51 loans, 6 with a
cosigner) on the DEMO lender's two programs, through the real loan load (agency `SAMPLE`), so they get account and
loan numbers, terms and pending repayment disclosures. The SSNs are 999-00-xxxx (never issued), phones 555-01xx,
emails at example.com. It's the same list every time, so running it again adds nothing. Loaded on helmsdev02 on
2026-11-05.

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

### Delinquency job (days past due and late fees)

`src/Jobs/Sls.Jobs.Delinquency`. For every active loan it brings **days past due**, **amount past due** and
the **date of first delinquency** up to date from the payment schedule, and charges the **late fee, one per
missed installment**, once that installment is as late as the program's fee step (a late-schedule step with the
action *Charge late fee*; Q-113). It also runs the late schedule's **emails and letters** (Q-149): each step fires once
when the loan reaches it, to the borrower and the cosigner, a failed one is tried once more the next night, and a step re-arms when
payments bring the loan back below it. Letters go to the print folder (`Letters:PrintFolder`); emails need the **Email server**
page filled in. `CALL` steps get a pending action row for the **Call Queue** page, where staff record the outcome (a call nobody answers comes back once the next night). It prints each fee, email and
letter. The default day is today in US Central time.

**Before scheduling this job on an environment**, check that environment's mail server setting: with a real mail server set up,
the job really emails the borrowers and cosigners of every late loan in that database. `--dry-run` sends nothing.

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
dotnet run --project src/Jobs/Sls.Jobs.Delinquency -- --dry-run                    # work it out, save nothing
dotnet run --project src/Jobs/Sls.Jobs.Delinquency                                 # run for today
dotnet run --project src/Jobs/Sls.Jobs.Delinquency -- --as-of 2026-11-30 --loan 00000018   # one loan, a given day
```

Running it twice charges nothing extra, because each installment is charged once. Exit code 1 means some loans failed.

### Deferment job (pending repayment terms, start of repayment)

`src/Jobs/Sls.Jobs.Deferment`. For every deferred loan in an open deferment it makes the repayment terms, as pending, the number of days before the
deferment ends that its **deferment type** says (Deferment Types page), and marks them for the repayment disclosure (the letter run makes it). The day
after the deferment ends it makes the loan active with its due date and puts it in its borrower's billing group. If the payment search can't settle the
terms, they are made without a disclosure and the loan stays deferred until staff review them (Deferred Loans report, Payment Terms page). If the program has a repayment notice email template, the borrower is emailed when the terms are made.

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
dotnet run --project src/Jobs/Sls.Jobs.Deferment -- --dry-run                      # work it out, save nothing
dotnet run --project src/Jobs/Sls.Jobs.Deferment -- --as-of 2027-02-05 --loan 00000018   # one loan, a given day
```

Run it before the letter run. It's safe to rerun. Exit code 1 means some deferments failed.

### End-of-day job (cash / non-cash)

Its own program (`src/Jobs/Sls.Jobs.EndOfDay`, [docs/09-reports.md](docs/09-reports.md)). It snapshots every
loan's balances and checks the day's transactions explain every change; anything else is an **advice**, shown
on the website under Reports › Cash / non-cash.

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
dotnet run --project src/Jobs/Sls.Jobs.EndOfDay                                   # the business day that just ended
dotnet run --project src/Jobs/Sls.Jobs.EndOfDay -- --business-date 2026-11-30     # a given day (in order only)
```

Schedule it often (for example every 15 minutes): it does nothing until a business day has ended
(Settings › Business day cutoff), then checks that day once. The **first run ever is a baseline** that only
records balances. Exit code 1 means advices were found.

### Billing run (monthly bills)

Its own program (`src/Jobs/Sls.Jobs.Billing`, [docs/02-data-model.md](docs/02-data-model.md), "The billing run").
It makes each loan's (or billing group's) monthly bill the program's *Bill days before due* ahead of the due date,
fills the lender's bill template, saves it, and writes it to the print folder (`Billing:PrintFolder`; on
helmsdev02 `C:\Services\SlsJobs\print\bills`). Run it after the interest job.

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
dotnet run --project src/Jobs/Sls.Jobs.Billing -- --dry-run              # work it out, save nothing
dotnet run --project src/Jobs/Sls.Jobs.Billing                           # the bills due today
dotnet run --project src/Jobs/Sls.Jobs.Billing -- --as-of 2026-11-30     # as if it were another day
```

Before the first bill, upload a template on **Bill and Letter Templates** (the sample is `docs/samples/InstallmentBillTemplate.pdf`)
and fill in the lender's **Billing** tab (payment mailing address and template). Development has no print folder
set, so bills are kept in the database only; download them on **Billing Statements**. A loan is billed once per
due date, so running it twice makes nothing new. Exit code 1 means some bills couldn't be made; the report says why.

### Forgiveness run (forgiveness batches)

Its own program (`src/Jobs/Sls.Jobs.Forgiveness`, [docs/02-data-model.md](docs/02-data-model.md), "Forgiveness methods, the query, batches and reversal").
It posts the saved list of every forgiveness batch a person has submitted (Forgiveness Batches page): one forgiveness payment per loan, with the loan
program's **forgiveness payment code**, in the standard order (late fees, interest, principal), as **non-cash**. Each loan is checked again first; a loan that no
longer qualifies is skipped with the reason. A loan's payment and its place on the list are saved together, so rerunning never forgives a loan twice. It runs
at 00:55, after the late fees are charged and before the bills and the ACH files, and does nothing (and logs nothing) when no batch is waiting.

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
dotnet run --project src/Jobs/Sls.Jobs.Forgiveness -- --dry-run              # work out what it would post, save nothing
dotnet run --project src/Jobs/Sls.Jobs.Forgiveness                           # post what's waiting, effective today
dotnet run --project src/Jobs/Sls.Jobs.Forgiveness -- --as-of 2026-11-30     # as if it were another day
```

Exit code 0 = nothing to do or all done, 1 = a batch with a problem (for example its program has no forgiveness payment code) or a loan that couldn't be posted, 2 = bad arguments.

### Letter run (repayment disclosures)

Its own program (`src/Jobs/Sls.Jobs.Letters`, [docs/02-data-model.md](docs/02-data-model.md), "The disclosure run").
It makes the Loan Repayment Disclosures waiting: new loans, changed payment terms and staff requests, one per
billing group and template (or per same-day new loans, or per loan). It fills the loan program's disclosure template, saves it, and
writes it to the print folder (`Letters:PrintFolder`; on helmsdev02 `C:\Services\SlsJobs\print\letters`). Run it
after the interest job.

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
dotnet run --project src/Jobs/Sls.Jobs.Letters -- --dry-run              # work it out, save nothing
dotnet run --project src/Jobs/Sls.Jobs.Letters                           # what's waiting today
dotnet run --project src/Jobs/Sls.Jobs.Letters -- --as-of 2026-11-30     # as if it were another day
```

Before the first disclosure, upload the template on **Bill and Letter Templates** with *Used for* = Repayment
disclosure (the sample is `docs/samples/LoanConversionToRepayTemplate.pdf`), and pick it on the lender's
**Billing** tab. Loans' terms are marked sent once disclosed, so running it twice makes nothing new. Exit code 1
means some couldn't be made; the report says why, and they're tried again the next run.

### Accessibility check (must pass before every release)

Every page must meet WCAG 2.1 A and AA (docs/01, R-99). `tools/UiCheck` has a command that checks it with axe-core in headless Chrome: it finds every page from the
`@page` lines in `src/Sls.Web`, and scans each page, each of its tabs, and the state after each "Add a ..." button. It first checks it can fail (axe must flag
a known-bad page), then prints `NO VIOLATIONS` and exits with 0, or lists what failed and exits with 1. It also lists items axe can't decide, to look at by hand.
Set it up the same way as the picture steps below (a second copy of the site on port 5299 against a throwaway LocalDB database):

```powershell
$env:DOTNET_ENVIRONMENT = "Development"
dotnet run --project tools/UiCheck -- setup                      # once: the throwaway database, sample data, your login granted every field
dotnet build src/Sls.Web -o $env:TEMP\sls-web-check              # then start that copy on :5299 (see "How-to guides" below)
dotnet run --project tools/UiCheck -- a11y                       # every page, tab and added row; add a word (a11y loans) to scan only matching pages
```

The full report is written to `%TEMP%\sls-uicheck\accessibility.md`. Axe finds only part of the problems: before go-live also test with a screen reader
(NVDA or JAWS), at 200% zoom and in Windows high-contrast mode (docs/05, "Look and feel").

### How-to guides (Help)

The staff guides are Markdown files in `docs/help`, one per page, with pictures in `docs/help/images`
([docs/05-website-pages.md](docs/05-website-pages.md), "Help"). Edit the `.md` file and reload the Help page; a
developer's site reads `docs/help` directly. When a page changes, update its guide in the same commit.

To re-capture the pictures (sample data only, on a throwaway LocalDB database; needs Google Chrome):

```powershell
cd tools\UiCheck
dotnet run -- setup                                   # database Sls_UiCheck: sample lender, programs, two loans (and the
                                                      # end of day's first run, before the loans, so eod has activity)
# in another terminal, from the repo: start a site copy on port 5299 against that database
dotnet build src/Sls.Web -o $env:TEMP\sls-web-check
$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:ConnectionStrings__Sls = "Server=(localdb)\MSSQLLocalDB;Database=Sls_UiCheck;Integrated Security=True;TrustServerCertificate=True;"
dotnet $env:TEMP\sls-web-check\Sls.Web.dll --urls http://localhost:5299 --contentRoot (Resolve-Path src\Sls.Web)
# back in tools\UiCheck:
dotnet run -- ui 00000018                             # a billing group, group payment, bill template, lender billing, message
dotnet run -- bill                                    # a bill for the sample loans
dotnet run -- letters                                 # disclosure template, lender and program setup, letter run, a request
dotnet run -- eod                                     # today's end of day (Cash / Non-Cash report) and a sample permission template
dotnet run -- scra                                    # a SCRA check with a made-up DMDC return (SCRA Checks page)
dotnet run -- activity                                # sample staff changes (as two made-up staff) and two past-due loans: User Activity and Delinquent Loans pictures
dotnet run -- shots                                   # all pictures; or: dotnet run -- shots payments
dotnet run -- terms 1280                              # check the payment terms row fits, and a reversed payment, at a screen width
dotnet run -- fit ach-return-rules 1366 1280 1024     # does a page's table need sideways scrolling at each screen width? (and a picture of each)
dotnet run -- mdpdf ..\..\docs\api\borrower-view-guide.md out.pdf [layout.png]   # a Markdown document as a standalone PDF to hand to someone outside (no site needed)
```

The `ui` step takes the first sample loan's number; `setup` prints it (00000018 in a new database). Drop the `Sls_UiCheck` database afterwards.

#### Walk-through videos

A guide can also have a narrated video, `docs/help/videos/<guide>.mp4`, shown at the top of its Help page. The
tool records the site in hidden Chrome while a drawn pointer, a yellow outline and captions walk through the page,
and a Windows voice reads each caption. Nothing is saved: edits are undone and new records cancelled. Each page's
script (what to point at and what to say) is a method named after its guide: `Lenders` in `tools/UiCheck/Video.cs`, the
others in `tools/UiCheck/Videos/<Name>.cs`. Scripts never save, so they can be re-recorded at any time.

```powershell
# with the site copy on port 5299 running, as above:
dotnet run -- video lenders                           # writes docs/help/videos/lenders.mp4 (about 4 minutes)
dotnet run -- video all                               # every page that has a script, one after another (over an hour)
```

- **Product overview** (about 5 minutes, for decision makers; not a Help guide): script in `tools/UiCheck/Videos/Overview.cs`.
  Needs the full sample data (`setup`, `ui`, `bill`, `letters`, `eod`, `scra`). Record it with
  `$env:SMOKE_VIDEOS = "<repo>\docs\videos"; dotnet run -- video overview` → `docs/videos/overview.mp4`. It lists unbuilt
  work as "What's next", so update its closing cards when a phase ships.
- Needs the full **ffmpeg** to add the voice: `winget install Gyan.FFmpeg`. If winget says *Access is denied* at
  the end, copy the `bin` folder from the unpacked download under `%TEMP%\WinGet` to `%LOCALAPPDATA%\Programs\ffmpeg`,
  which the tool also checks (or set `FFMPEG` to ffmpeg.exe).
- The first run also downloads Playwright's own small recorder. On the office network that download fails with
  `SELF_SIGNED_CERT_IN_CHAIN`; export the Windows root certificates to a PEM file and set `NODE_EXTRA_CA_CERTS` to
  it for that one run.
- The voice is Zira; set `SMOKE_VOICE` to `Mark` or `David` for another.
- Re-record a page's video in the same change as its guide when the page's buttons, labels or rules change.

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
dotnet run --project src/Sls.Api -- --list-api-keys                       # also shows what each key may do
dotnet run --project src/Sls.Api -- --set-api-access "Borrower portal" --view on --contact on --ach on
dotnet run --project src/Sls.Api -- --deactivate-api-key "Origination system"
```

Administrators normally do this on the website's **API Clients** page. A new key may only load loans. `--set-api-access` turns on the account access routes (Q-101,
[docs/04](docs/04-loan-load-api.md#account-access--q-101-r-49--r-53-built-2026-11-06)): `--view`, `--contact`,
`--ach`, and `--load`, each `on` or `off`. Switches left out stay as they are.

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

### Test copy on helmsdev02 (Windows sign-in, test data only)

Others on the Nelnet network can try the site at **https://helmsdev02:7238**. It runs there as the Windows
service `SlsTestSite`, signs each person in with their own Windows account, and uses the **UAT database**
(`ScholarshipLoanServicing`, not the Dev copy; never put real borrower data in it, Q-53). It carries its own .NET, so the server needs
nothing installed. Scripts are in [deploy/](deploy/).

**Once, on your PC** (helmsdev02 must be reachable). This moves the encryption keys from your Windows profile
into the database, locked with a certificate only your PC and helmsdev02 have
([03](docs/03-security-and-permissions.md#encryption-keys-until-phase-9--2026-11-03)):

```powershell
dotnet ef database update -p src/Sls.Infrastructure -s src/Sls.Api      # adds the DataProtectionKeys table
.\deploy\new-keyring-certificate.ps1                                     # makes the certificate; asks for a .pfx password
dotnet run --project src/Sls.Api -- --move-keys-to-database              # should end "N of N encrypted values can be read"
dotnet user-secrets list --project src/Sls.Api                           # note Security:SsnHmacKey for the server (don't save it anywhere)
```

Restart your own site and **Reveal** an SSN to check it still reads. If the move reports values it can't read,
stop and ask before going on.

**Build the package** (now, and before every update):

```powershell
.\deploy\publish-test-site.ps1                                           # makes artifacts\sls-test-site.zip
```

**On helmsdev02** (Remote Desktop, as an administrator):

1. Copy `artifacts\sls-test-site.zip` and, the first time, `sls-keyring.pfx` from your Desktop to the server
   (copy and paste through Remote Desktop works). Unzip the zip, e.g. to `C:\Temp\sls-test-site`.
2. Open PowerShell **as administrator** and run:
   ```powershell
   cd C:\Temp\sls-test-site
   Set-ExecutionPolicy -Scope Process Bypass
   .\install-test-site.ps1 -PfxPath C:\Temp\sls-keyring.pfx    # first time; asks for the .pfx password and the SSN matching key
   .\install-test-site.ps1                                     # every later update
   ```
3. The first time, **delete the .pfx** from the server and from your Desktop. (If it's ever needed again, run
   `new-keyring-certificate.ps1` again: it re-exports the same certificate.)

**Dev copy (second site on the Dev database).** The same package also installs a separate copy for work in progress:
the Windows service `SlsDevSite` at **https://helmsdev02:7239** on `ScholarshipLoanServicing_Dev`, with the help assistant
switched on (offline provider). It has its own folder (`C:\Services\SlsDevSite`), secrets, database login and firewall
rule, so installing or rebuilding it never touches `SlsTestSite` or the UAT database. Its database and port are set by
environment variables on the service, which `install-test-site.ps1 -Target Dev` writes. On helmsdev02, as an
administrator, from the unzipped package:

```powershell
.\install-test-site.ps1 -Target Dev     # first time: asks for the SSN matching key; the key ring certificate is already there
.\install-test-site.ps1 -Target Dev     # every later update
```

The SSN matching key must be the one the Dev database was loaded with (your user secrets `Security:SsnHmacKey`).
Add each person on the Dev database's Users page (your own account is already there). To put an API key on the dev copy later,
add `HelpAssistant__Provider=Anthropic` and `HelpAssistant__ApiKey=...` to the service's environment (admin-only registry
value) rather than any file in the repo.

**Testers.** Add each person on the Users page by their Windows name, e.g. `US\rgraham` (not
`rgraham@nelnet.net`), give them permissions, and click **Save permissions**. Until a Nelnet certificate for
helmsdev02 is installed (the script picks one up automatically), browsers warn that the site's certificate
is self-signed.

**Stopping the warning for testers (self-signed certificate).** On helmsdev02, as an administrator, export the
*public* part of the site's certificate (never the private key or a .pfx) to a folder testers can reach:

```powershell
$cert = Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.HasPrivateKey -and $_.DnsNameList.Unicode -contains 'helmsdev02' } |
    Sort-Object NotAfter -Descending | Select-Object -First 1
Export-Certificate -Cert $cert -FilePath C:\Temp\helmsdev02-test-site.cer
```

Each tester then double-clicks the `.cer` file › **Install Certificate** › **Current User** › **Place all
certificates in the following store** › **Browse** › **Trusted Root Certification Authorities** › **Finish**, and
answers **Yes** to the security warning (no administrator rights needed). Then they close every browser window
and open https://helmsdev02:7238 again. Or, in PowerShell:
`Import-Certificate -FilePath <path>\helmsdev02-test-site.cer -CertStoreLocation Cert:\CurrentUser\Root`.
Edge and Chrome use this store; Firefox too, as long as its `security.enterprise_roots.enabled` setting is on
(the default on Windows). The self-signed certificate lasts a year; if the script makes a new one, send it out
again. A Nelnet-issued certificate replaces all of this.

**Keep in mind:**
- A migration you apply from your PC changes the test copy's database at once. **Build and install the test
  copy again after every migration**, or its pages may fail.
- The package is built from your working folder, including changes not yet committed.
- Errors are in Event Viewer → Windows Logs → Application on helmsdev02 (source `Sls.Web`).
- To stop it: `Stop-Service SlsTestSite`. To remove it: `sc.exe delete SlsTestSite`, then delete
  `C:\Services\SlsTestSite` and `C:\Services\SlsTestSite-secrets`.

### Scheduled jobs on helmsdev02

helmsdev02 has no .NET SDK, so `dotnet run` doesn't work there. The jobs are packaged like the site, carrying
their own .NET. On your PC:

```powershell
.\deploy\publish-jobs.ps1                                                # makes artifacts\sls-jobs.zip
```

On helmsdev02, as an administrator: copy the zip over, unzip it, and run `.\install-jobs.ps1` in that folder (the service, folder and task names can be chosen: docs/12, "Names at install").
It copies the jobs to `C:\Services\SlsJobs`, gives the computer's SYSTEM account read/write on the database,
and creates **one** Task Scheduler task under **Pegasus**, run as SYSTEM: **Heartbeat**, every minute.

**When each job runs is data, not a task** (R-132 – R-138, [docs/help/job-schedule.md](docs/help/job-schedule.md)). The heartbeat (`Run\Sls.Jobs.Run.exe tick`) reads the
`JobSchedules` table every minute and starts the jobs that are due, so the **Job Schedule** page changes a time, turns a job off, or runs one now, with no change on the server (and the
same page works in AWS, where one EventBridge schedule starts the heartbeat). A job's row is added from this table the first time the heartbeat runs, and is never changed by an install:

| Job | Default | What |
|-----|---------|------|
| Accrual | Every night at 00:15 | Charges interest through yesterday |
| Delinquency | Every night at 00:45 | Updates days and amount past due and charges late fees (Q-113), before the bills |
| Deferment | Every night at 00:50 | Makes pending repayment terms ahead of the end of a deferment, and starts repayment the day after it ends (Q-131), before the disclosures |
| Forgiveness | Every night at 00:55 | Posts the submitted forgiveness batches, after the late fees and before the bills and the ACH files |
| Billing | Every night at 01:00 | Makes the bills due today into `C:\Services\SlsJobs\print\bills` (Q-97) |
| Ach | Every night at 01:20 | Posts the ACH debits whose day has come, and builds each lender's Nacha file for the next banking day into `C:\Services\SlsJobs\ach\outbound` (R-109) |
| Letters | Every night at 01:30 | Makes the waiting Loan Repayment Disclosures into `C:\Services\SlsJobs\print\letters` (Q-89) |
| EndOfDay | Every 15 minutes | Once a business day has ended, snapshots balances and runs the cash/non-cash check |
| AchReturns | Every 15 minutes | Loads the bank's return and notification files dropped in `C:\Services\SlsJobs\ach\inbound`, reverses returned payments, and lists what needs a person; does nothing when there is no new file (R-112) |

- **Run one now:** the **Run now** button on the Job Schedule page (the next heartbeat starts it), or by hand on the server:
  `C:\Services\SlsJobs\Run\Sls.Jobs.Run.exe Accrual` (or `.\run-job.ps1 -Job Accrual`, a thin starter for it).
- Run log: every run is recorded in the database (the `JobRuns` table) and shown on the **Job Runs** page, with a traffic light under the login name for people who can view it ([docs/help/job-runs.md](docs/help/job-runs.md)). A run that found nothing to do is kept for a week, every other run for 13 months. Only if the database can't be reached does the wrapper write the old flat file, `C:\Services\SlsJobs\logs\<job>-<yyyy-MM>.log`.
- **Site id and hooks** (docs/12-site-setup-and-hooks.md): `.\install-jobs.ps1 -SiteId ACME` names the client; then an optional `hooks\<Job>.ACME.begin.ps1` runs before a job and `.end.ps1` after it (settings overrides, renaming or moving files). A failing begin hook stops the job (exit 91), a failing end hook is logged (exit 92). Examples are in the package's `hooks-examples` folder; the list of configuration points is in docs/12.
- Update: apply the migrations first (the heartbeat needs the `JobSchedules` table), then build and install again (the old programs are replaced, the old per-job tasks are removed,
  the logs kept). Remove: delete the tasks in Task Scheduler and `C:\Services\SlsJobs`.
- Running a job from your PC as well is safe: interest is never charged twice and each business day is
  checked once.

**The same jobs against the Dev database.** `publish-jobs.ps1` makes one zip for both. On helmsdev02, as an administrator, from the
unzipped folder:

```powershell
.\install-jobs.ps1 -Target Dev                                           # the UAT jobs are left alone
C:\Services\SlsDevJobs\Run\Sls.Jobs.Run.exe Accrual --target Dev           # run one now (or Run now on the Dev site's Job Schedule page)
```

It installs a second set: programs, logs and print folders in `C:\Services\SlsDevJobs`, its own **Heartbeat** task under **Pegasus Dev** in
Task Scheduler, and read/write for SYSTEM on `ScholarshipLoanServicing_Dev` only (`dev-jobs-login.sql`). The jobs get the Dev connection string
and print folders from environment variables that `run-job.ps1 -Target Dev` sets, so the programs are identical to the UAT ones. The two sets share
no files, tasks or database; reinstall Dev as often as you like. After a Dev migration that changes a job, publish and install again.
The Dev database has no mail server set up (Email Server page), so the late and repayment emails are only reported, not sent, until you add one.

**Sharing from your own PC instead** needs a firewall rule, which only an administrator of your PC can add.
If one is added (TCP 7238, domain network), `dotnet run --project src/Sls.Web --launch-profile https-network`
shares it at `https://rmt-540829l:7238` while it's running.

### Running in a container (groundwork for AWS)

The one [Dockerfile](Dockerfile) builds the website, the API or any job; `PROJECT` picks which (see its first lines).
It needs Docker, which isn't on every PC. The image installs the Liberation Sans fonts the PDFs use, listens on port 8080
and trusts a load balancer's `X-Forwarded-*` headers. **Nothing secret goes in the image: every setting is an
environment variable** (a double underscore stands for the colon in a setting's name):

| Setting | Environment variable |
|---|---|
| Database | `ConnectionStrings__Sls`, with a SQL login (`User Id=...;Password=...`): there is no Windows login in a container |
| Environment | `ASPNETCORE_ENVIRONMENT=Production` (or `Test`) |
| Sign-in | `Authentication__Mode=EntraId`, `AzureAd__TenantId`, `AzureAd__ClientId` |
| Key ring certificate | `DataProtection__CertificatePfxBase64` (the .pfx as base64 text) or `DataProtection__CertificatePfxFile` (a mounted file), and `DataProtection__CertificatePfxPassword` |
| SSN matching key | `Security__SsnHmacKey` |
| Print folders | `Billing__PrintFolder`, `Letters__PrintFolder` (a container's own disk is lost when it stops: mount a volume until the S3 store exists) |

A job is the same image with the job's arguments: `docker run ... sls-accrual --as-of 2026-11-30 --dry-run`.
Logs go to the console only. Everything above is checked only by building the solution and running the tests: the
image itself hasn't been built or run yet (no Docker here), so expect to fix small things the first time.

## How we proceed

1. **Review these documents.** Correct anything I got wrong. The most important file is
   [07-open-questions.md](docs/07-open-questions.md). Answer what you can and mark the rest "unknown".
2. **Lock the data model** ([02-data-model.md](docs/02-data-model.md)). Changing tables later is the most
   expensive kind of change, so get this right first.
3. **Build in phases** ([08-roadmap.md](docs/08-roadmap.md)). Each phase produces something you can run
   and check before the next one starts.
4. **Keep these documents current.** When a decision changes, update the document first, then the code.

### Dev and UAT databases

Both are on helmsdev02 and share one encryption key ring (the `DataProtectionKeys` table was copied with the data) and
the same `Security:SsnHmacKey`, so the same certificate and secrets work for both.

| | Database | Used by | Changes when |
|---|---|---|---|
| **Dev** | `ScholarshipLoanServicing_Dev` | your PC: `dotnet run`, `dotnet ef`, the API, CommonLineLoader (default); the `SlsDevSite` service and the `Pegasus Dev` scheduled jobs on helmsdev02 | any time |
| **UAT** | `ScholarshipLoanServicing` | the `SlsTestSite` service and scheduled jobs (`Test` settings) | when you promote a release |

**Develop** against Dev as before: `dotnet ef database update` and every command above use it, because the
`Development` settings (`src/*/appsettings.Development.json`) point at it.

**Promote a release to UAT** (after the change works in Dev):

```powershell
$uat = "Server=helmsdev02;Database=ScholarshipLoanServicing;Integrated Security=True;TrustServerCertificate=True;"
dotnet ef migrations script --idempotent -p src/Sls.Infrastructure -s src/Sls.Api    # review the SQL first
dotnet ef database update -p src/Sls.Infrastructure -s src/Sls.Api --connection $uat
.\deploy\publish-test-site.ps1; .\deploy\install-test-site.ps1                       # rebuild and reinstall the site (and jobs if they changed)
```

**Refresh Dev from UAT** (throws away everything in Dev; take a copy of anything you want to keep first):

```sql
BACKUP DATABASE ScholarshipLoanServicing TO DISK = N'd:\DataBases\Data\SlsDevCopy.bak' WITH COPY_ONLY, INIT, FORMAT;
ALTER DATABASE ScholarshipLoanServicing_Dev SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
RESTORE DATABASE ScholarshipLoanServicing_Dev FROM DISK = N'd:\DataBases\Data\SlsDevCopy.bak' WITH REPLACE,
  MOVE N'ScholarshipLoanServicing' TO N'd:\DataBases\Data\ScholarshipLoanServicing_Dev.mdf',
  MOVE N'ScholarshipLoanServicing_log' TO N'd:\DataBases\Log\ScholarshipLoanServicing_Dev_log.ldf';
ALTER DATABASE ScholarshipLoanServicing_Dev SET MULTI_USER;
```


**Demo loans on UAT** (2026-11-20): `--load-demo-scenarios` adds three made-up loans (DEMO-LATE, DEMO-DEFER, DEMO-FEES), the INSCHOOL and FORBEAR deferment types and switches on the returned payment ($25) and skip tracing ($30) fees of the DEMOFIX program. It runs with the Development environment but against UAT, so the keys are the real ones (never use `tools/UiCheck`, which has none): `$env:ConnectionStrings__Sls = "<the UAT string above>"; $env:ASPNETCORE_ENVIRONMENT = "Development"; dotnet run --project src/Sls.Api -- --load-demo-scenarios`. Safe to run again. DEMO-LATE shows days past due and its late fee once the nightly Delinquency job has run. **ACH demo:** after the ACH job has built a file (`Sls.Jobs.Ach`), `--make-demo-return --trace <the debit's trace number> --code R01 --out <the Ach:InboundFolder>` (same environment and connection string as above) writes a made-up bank return file; the pickup job `Sls.Jobs.AchReturns` then reverses the payment. The file holds the demo bank account in plain text, so use it only on a test copy.
Dev-only sample data (`--seed-dev-data`, `--load-sample-loans`) is run against Dev; UAT got its copy of it on 2026-11-13.
#   P e g a s u s  
 