# 12. Site setup and hooks

Pegasus is built so that it can serve a client whose standards differ from ours (file names, folders, how the bank's files arrive) **without a code change**. What differs
per client is kept in three places, from the most to the least common:

1. **Lender settings** in the website (Lenders page): the bank's values for the NACHA file, the pull date, prenotes and the rest. Data entry, no script.
2. **Settings** of the jobs and the site (`appsettings.*.json`, or an environment variable that overrides them): folders, the file name pattern, the time zone.
3. **Site hooks**: a short PowerShell script a client may have *before* or *after* a job (decided 2026-11-24, Q-162). Most jobs for most clients have none.

## Names at install (Windows, R-153)

The standard names are fine for the test server. A client install can choose its own, so the service and folders read as that client's:

| What | Installer option | Default (Test / Dev) |
|---|---|---|
| Website service name (also the account `NT SERVICE\<name>`, the database login and the secrets folder `<InstallPath>-secrets`) | `install-test-site.ps1 -ServiceName` | `SlsTestSite` / `SlsDevSite` |
| Website folder | `install-test-site.ps1 -InstallPath` | `C:\Services\<ServiceName>` |
| Name Services and Task Manager show | `install-test-site.ps1 -DisplayName` | `Pegasus (test)` / `Pegasus (dev)` |
| Jobs folder | `install-jobs.ps1 -InstallPath` | `C:\Services\SlsJobs` / `C:\Services\SlsDevJobs` |
| Task Scheduler folder of the heartbeat | `install-jobs.ps1 -TaskFolder` | `\Pegasus\` / `\Pegasus Dev\` |

Example: `.\install-test-site.ps1 -ServiceName PegasusUat -InstallPath D:\Pegasus\Site -DisplayName "Pegasus UAT"`, then `.\install-jobs.ps1 -InstallPath D:\Pegasus\Jobs -TaskFolder Pegasus`. Use the **same options each time you reinstall**: a different service name installs a second service, it does not rename the first. If NexusOrchestrator is the scheduler and the jobs folder is not the default, set `Scheduler:Nexus:Command` to start `<jobs folder>\Run\Sls.Jobs.Run.exe`. On AWS or GCP none of this applies: the names belong to the container and cloud setup.

## Site id

An install has a **site id**: a short name for the client, letters, digits, `-` and `_`, up to 30 (for example `ACME`). It is written by the job installer
(`install-jobs.ps1 -SiteId ACME`; `-SiteId none` removes it) to `site-id.txt` next to `run-job.ps1`, and kept across reinstalls. With no site id no hook is ever looked for.
The id is checked against that pattern before any path is built from it.

## Hooks

The one-minute heartbeat (Task Scheduler today) starts each due job through the **job launcher** (`Sls.Jobs.Run`, R-138), which starts the job program; `run-job.ps1` is only a thin starter for running a job by hand. In the install's `hooks` folder (`C:\Services\SlsJobs\hooks`) the launcher looks for:

| File | When | What it is for |
|---|---|---|
| `<Job>.<SiteId>.begin.ps1` | just **before** the job | set `$env:Section__Name` variables that override the job's settings for this run (for example `$env:Ach__FileNamePattern`); prepare files (turn the bank's own format into the standard Nacha file in `ach\inbound`; decrypt or unzip) |
| `<Job>.<SiteId>.end.ps1` | just **after** the job | rename, move or encrypt what the job wrote (for example the ACH debit file for this client's pick-up) |

`<Job>` is the job's name in `run-job.ps1`: `Accrual`, `Delinquency`, `Deferment`, `EndOfDay`, `Billing`, `Ach`, `AchReturns`, `Letters`, `Forgiveness`. A hook that isn't there is skipped
without a word. Examples are in the package's `hooks-examples` folder (not installed): copy one to `hooks`, rename `EXAMPLE` to the site id, and change it.

**Parameters.** Both hooks are called with `-Job -SiteId -Root -Target`. The end hook also gets `-JobExitCode` and `-JobOutput`. Whatever a hook writes goes to the job's log
(the run's hook output on the **Job Runs** page, or the flat file `logs\<job>-<yyyy-MM>.log` when the database could not be reached); a hook that works and says nothing leaves no trace (the returns job runs every 15 minutes).

**Failures** (decided 2026-11-24):

- A **begin hook that fails** (an error, or a non-zero exit code) **stops the job**. It is not run, the run is recorded with the hook's words, the launcher exits **91** and the run shows as an Error on Job Runs.
  Running the job on half-set settings is worse than missing a night; the next run, or a run by hand, makes up the day because the jobs are safe to run again.
- An **end hook that fails** is logged and the launcher exits **92** (unless the job itself failed, then its own code). The job has already done its work, so it is **never run again** because of a hook.

**Safety.**

- The jobs run as SYSTEM, so the `hooks` folder is writable by administrators only (the installer sets this). A hook is code: review it like code.
- The ACH debit and return files hold **real bank account numbers**. A hook sends them only where the client's process expects, and **never writes a file's contents to the log** (a file name is fine).
- Pegasus keeps its own copy of every file it builds or loads (ACH Files page, *Download a copy*), so renaming or moving the file in the folder loses nothing. That page shows Pegasus's name, not the renamed one.
- A hook must be quick and safe to run twice.

## Configuration points

Every setting a client might need to change. Add a row here whenever a new setting or hook point is added.

| Setting (or environment variable) | Used by | What it does | Default | Set per |
|---|---|---|---|---|
| `ConnectionStrings:Sls` (`ConnectionStrings__Sls`) | site, API, all jobs | the database | the package's own | install |
| `Business:TimeZone` | all | the time zone that decides "today" and "yesterday" | Central | install |
| `Ach:OutboundFolder` | Ach | where debit files are written, one folder per lender | `ach\outbound` under the install | install |
| `Ach:FileNamePattern` | Ach | debit file name; `{lender}`, `{date}` (yyyyMMdd), `{modifier}` (A, B, …) | `{lender}_ACH_{date}_{modifier}.ach` | install or site (begin hook) |
| `Ach:InboundFolder` | AchReturns | where the bank's return and notification files are picked up | `ach\inbound` | install |
| `Ach:ProcessedFolder`, `Ach:ErrorFolder` | AchReturns | where a file is moved when read, or when it could not be read (never deleted) | `processed\<date>`, `error` under the inbound folder | install |
| `Ach:StableSeconds` | AchReturns | a file is read once it has not changed for this long | 60 | install |
| `Billing:PrintFolder` | Billing | where the bill PDFs go | `print\bills` | install |
| `Letters:PrintFolder` | Letters | where letters and disclosures go | `print\letters` | install |
| `DataProtection:CertificateThumbprint`, `…PfxFile`, `…PfxPassword` | site, jobs | the key ring certificate that protects stored secrets (never committed) | none | install |
| `Authentication:Mode`, `AzureAd:*` | site | Entra ID sign-in; `Development` mode only on dev PCs | Entra ID | install |
| `HelpAssistant:*` | site | the help assistant's provider and switch | see docs/11 | install |
| `Security:StaffIpRanges` | site | the **staff IP range** (R-145): the networks the staff website answers, such as `10.1.0.0/16,203.0.113.5` (commas, semicolons or spaces; IPv4 or IPv6). Any other address gets a plain 403 before sign-in. This computer is always allowed. A bad entry stops the site starting. Not the API for the originating system | empty = no restriction | install |
| `Scheduler:Provider`, `Scheduler:Nexus:BaseUrl`, `ApiKey`, `CustomerId`, `JobPrefix`, `Command`, `Target` | site | which scheduler starts the jobs: `Internal` (the one-minute heartbeat) or `Nexus` (NexusOrchestrator, R-146 – R-152, Q-171; built 2026-12-08). `CustomerId` is the Nexus folder the key is limited to; `JobPrefix` (default `Pegasus `) starts each job's name in Nexus; `Command` is the script Nexus runs (`{job}` and `{target}` filled in; default starts `C:ServicesSlsJobsRunSls.Jobs.Run.exe {job} --nexus`); `Target` is Test or Dev. `Sls.Jobs.Run nexus-sync` adds or corrects the jobs in Nexus (`--remove` takes them out). The key is a secret, never shown or committed | `Internal` | install |
| `Security:TrustedProxies` | site | the load balancer or proxy addresses (same format) whose `X-Forwarded-For` header is believed, so the range sees the real caller. **Needed behind AWS load balancers**, otherwise the range would see the load balancer's address | empty = no proxy trusted | install |
| **Lender** (website): NACHA values, pull date, prenote settings, balanced file | Ach | what the bank assigns this client | none (required) | lender |
| **Site id** (`site-id.txt`) | run-job.ps1 | which hooks to look for | none | install |
| **Hook** `Ach.<SiteId>.begin.ps1` | Ach | change a setting for this client; make ready | none | site |
| **Hook** `Ach.<SiteId>.end.ps1` | Ach | rename, move or encrypt the debit file for this client's pick-up | none | site |
| **Hook** `AchReturns.<SiteId>.begin.ps1` | AchReturns | turn the bank's return files into standard Nacha in the inbound folder | none | site |
| **Hook** any `<Job>.<SiteId>.begin.ps1` / `.end.ps1` | any job | the same for the other jobs | none | site |

## What is not hook territory

Business rules (who is debited, what a late fee is, what a return does) are never in a hook: they are in the program and the data staff keep (return rules, lender and program
settings), so every client gets the same behaviour and a hook can't change money.

## Bank settlement (decided 2026-11-24, Q-162)

With no bank known, Pegasus doesn't read any one bank's settlement report. Staff type the **bank's settled amount** on the Daily totals row (ACH Files page; see
docs/02, "AchSettlement"), and Pegasus shows the difference from net expected. Later, if a client's report can be turned into one small standard file (date, lender, settled amount),
a `begin`/`end` hook can do that conversion and Pegasus can import the standard file; that import is not built yet.

## Using NexusOrchestrator as the scheduler (R-146 – R-152, Q-171)

Step by step, with questions and answers, in the staff guide **docs/help/nexus-scheduler.md** (also in the website's help, under Setup). In short: install Nexus on the same computer as the jobs, on Central time; make a *Pegasus* client folder and an `operator` API key limited to it; turn the heartbeat off (`install-jobs.ps1 -Scheduler Nexus`, which also sets the machine setting `Scheduler__Provider=Nexus`); put the `Scheduler` block in the site's secrets file (`C:\Services\SlsTestSite-secrets\secrets.json`) and restart the site. Opening the Job Schedule page then puts the nine jobs into Nexus. `install-jobs.ps1 -Scheduler Internal` goes back. **Nexus is not recorded as a video**: a recording needs a running Nexus; Nexus has its own narrated videos at `/help` on its own site.
