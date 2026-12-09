# Using NexusOrchestrator as the scheduler

Pegasus can start its jobs in one of two ways. **Today** a one-minute *heartbeat* in Windows Task Scheduler does it. **Or** NexusOrchestrator ("Nexus"), a separate scheduler with more features (weekday limits, holiday calendars, queues, retries, alert emails), can do it instead. It is always one or the other, never both, or every job would run twice.

Whichever you use, people keep working on the **Job Schedule** page (see the Job Schedule guide). With Nexus, Pegasus copies each change to Nexus for you. **You never have to create the jobs in Nexus by hand.**

This guide is for the person who sets it up (an administrator on the server). Steps are for the test server `helmsdev02`; the same steps work on any Windows server where the Pegasus jobs are installed. Nexus must run on **the same computer as the Pegasus jobs**, because it starts `C:\Services\SlsJobs\Run\Sls.Jobs.Run.exe`.

Do the setup **in the daytime**, not around the nightly runs (Accrual runs at 00:15 and the rest follow).

**If the site or the jobs were installed with their own names** (`-ServiceName`, `-InstallPath`, `-TaskFolder`; see "Names at install" in the setup document), use your names wherever this guide says `SlsTestSite`, `C:\Services\SlsJobs` or `\Pegasus\`. If the jobs folder is not `C:\Services\SlsJobs`, also add `"Command"` to the Nexus block in Part D, as the note there says.

## Part A. Install Nexus (once)

Nexus has its own full guide, `WINDOWS_SERVER_INSTALLATION_GUIDE.md` in its repository. In short, in an **administrator PowerShell**:

1. **Install the programs Nexus needs**: 64-bit **Python 3.11 to 3.13** for all users with "Add python.exe to PATH" ticked, the Microsoft Visual C++ 2015-2022 Redistributable (x64) on Windows Server 2016, and **NSSM** (the tool that runs Nexus as a Windows service). Check with `python --version`.
2. **Get Nexus**: `git clone https://github.com/12352-source/Nexus.git C:\NexusOrchestrator`, then `cd C:\NexusOrchestrator`.
3. **Install its packages**:
   `python -m venv .venv` then `.\.venv\Scripts\pip.exe install -r requirements.txt`
4. **Settings**: copy `.env.example` to `.env` and open it in Notepad. Set `AUTH_REQUIRED=true`, `DEFAULT_ADMIN_PASSWORD` (at least 10 characters), and the two keys the guide shows how to generate (`ENCRYPTION_MASTER_KEY` and `AUTH_SECRET_KEY`). **Save the encryption key in the team's password vault**: without it Nexus's stored passwords can't be opened. Leave `DATABASE_URL` empty for the test server (Nexus then keeps its data in a small built-in file database).
5. **Time zone**: the computer must be on **Central time**, because Nexus works in the computer's clock and the Job Schedule page shows Central. Check with `tzutil /g`; it must say `Central Standard Time`. (Pegasus cannot check this for you.)
6. **Start it as a service that survives restarts**:
   `nssm install NexusOrchestrator "C:\NexusOrchestrator\.venv\Scripts\python.exe" "C:\NexusOrchestrator\run.py"`, then `nssm set NexusOrchestrator AppDirectory "C:\NexusOrchestrator"`, then `Start-Service NexusOrchestrator`. Leave the service on its default account (Local System): that account already has the database access the Pegasus jobs need. A different account would first have to be given the same access.
7. **Check it**: open `http://localhost:8080/health`. It should say `"status": "ok"`. To open the dashboard from your own PC, allow port 8080 in the firewall (the Nexus guide has the one command).

## Part B. Make Pegasus's folder and key in Nexus (once)

1. Open `http://localhost:8080` (or `http://helmsdev02:8080` from your PC) and sign in as `admin` with the password from step A4.
2. Add a **client folder** named **Pegasus** (code `PEGASUS`). Note its **number** (the id). If you can't see it on screen, open `http://localhost:8080/docs`, try `GET /api/customers`, and read the `id` of Pegasus.
3. Open the **Access Control and API Keys** area and add an **API key**: name `Pegasus`, role **operator**, limited to the **Pegasus** folder. **Copy the key now**; Nexus shows it only once. A key limited to the folder can't touch anyone else's jobs.

## Part C. Stop the heartbeat

Do this first, so the jobs never have two starters:

1. In PowerShell: `Disable-ScheduledTask -TaskPath '\Pegasus\' -TaskName 'Heartbeat'`
2. Then: `[Environment]::SetEnvironmentVariable('Scheduler__Provider','Nexus','Machine')`. This is a second lock: if anything starts the heartbeat by mistake, it does nothing.

(In a newer jobs package the same is one step: run its installer with `.\install-jobs.ps1 -Scheduler Nexus`. The installer then keeps the heartbeat off every time it is reinstalled. Use `-Scheduler Internal` to go back.)

## Part D. Tell the Pegasus site to use Nexus

1. Open `C:\Services\SlsTestSite-secrets\secrets.json` in Notepad (as administrator). Add this next to what is already there, keeping the file valid (commas between items):

   ```json
   "Scheduler": {
     "Provider": "Nexus",
     "Nexus": { "BaseUrl": "http://localhost:8080", "ApiKey": "PASTE-THE-KEY-HERE", "CustomerId": 2 }
   }
   ```
   Use the folder number from step B2 for `CustomerId`. The key is a secret: it is never shown on a page or written to a log. **Mind the commas and the names**: a comma after every item except the last in a block, and the setting is spelled `CustomerId`. If the file is not valid, the site installer stops with a `ConvertFrom-Json` error; check it with `Get-Content C:\Services\SlsTestSite-secrets\secrets.json -Raw | ConvertFrom-Json`. The site installer **keeps** this block when you reinstall.
   If the jobs were installed somewhere other than `C:\Services\SlsJobs`, add a `"Command"` line to the Nexus block with the script Nexus runs, for example `"Command": "& \"D:\\Pegasus\\Jobs\\Run\\Sls.Jobs.Run.exe\" {job} --nexus --target Test\r\nexit $LASTEXITCODE"`. `{job}` is filled in for each job.
2. Restart the site: `Restart-Service SlsTestSite`.

## Part E. Check that it works

1. Sign in to Pegasus and open **Controls › Job Schedule**. At the top it says **NexusOrchestrator starts the jobs from this schedule**. There is no heartbeat time any more.
2. Opening the page puts the jobs into Nexus. Open the Nexus dashboard: you see nine jobs named **Pegasus Accrual**, **Pegasus Billing** and so on, in the Pegasus folder, with the times from the page.
3. Click **Run now** on **EndOfDay** (it has nothing to do and is safe). The message says it was started in Nexus. On **Job Runs** a new row appears within a few seconds, and the Nexus dashboard shows the run too.
4. Change a time on the page and **Save**. In Nexus the same job now shows the new time.

## Questions and answers

**Do people change anything about how they work?** No. They use the Job Schedule page exactly as before.

**Can a Pegasus user add or remove a job in Nexus from Pegasus?** Only in the limited way below. The Job Schedule page manages Pegasus's **nine standard jobs** (Accrual, Delinquency, Deferment, Forgiveness, Billing, Ach, Letters, EndOfDay and AchReturns). A person with the **change** permission can change a job's time or interval and **Save**, which updates that job in Nexus, and can turn a job **off or on**, which pauses or resumes it in Nexus. A person with the **run now** permission can ask Nexus to start one. The nine jobs are added to Nexus automatically the first time the page opens, so nobody adds them by hand. There is **no button to add a new job or to delete one**, and no permission for it: "remove from the schedule" means turn it off, and its settings and history stay. An administrator can take all of Pegasus's jobs out of Nexus with `Sls.Jobs.Run.exe nexus-sync --remove` on the server.

**Can I add my own job, such as a file mover, to Nexus?** Yes, but in **Nexus**, not in Pegasus: add it in the Nexus dashboard. Pegasus does not look at jobs it did not create (they don't start with `Pegasus `), and it never changes or deletes them. If people should be able to add their own jobs from the Pegasus page, that is a new feature that has to be designed first (what a job may run, and who may create one); ask for it.

**I changed a job directly in Nexus and it changed back.** On purpose: the Job Schedule page is the one place that owns the schedule. Each time the page opens, Pegasus puts Nexus back in line, and says so on the page. Settings Pegasus does not manage (holiday calendar, weekdays, alert emails) are set in Nexus; Pegasus leaves them alone.

**The page says "saved in Pegasus, but Nexus was not updated".** Nexus did not answer, or refused the key. Your change is kept. Fix the cause (is the `NexusOrchestrator` service running? is the key right and limited to the Pegasus folder?), then open the page again; it brings Nexus up to date.

**The page says "Nexus is not working", the status light is red.** Pegasus asks Nexus's `/health` address every half minute. Check `Get-Service NexusOrchestrator` and `http://localhost:8080/health`. No job will start until it answers again.

**Nexus shows a job as failed.** Only a real failure does. A job that needed a person (a *Warning* in Pegasus, for example the Letters job) is reported to Nexus as a success, so Nexus does not alert or retry; the Warning still shows on **Job Runs** and turns the status light yellow.

**A job started twice.** Both schedulers were on. Check that `Get-ScheduledTask -TaskPath '\Pegasus\' -TaskName 'Heartbeat'` says **Disabled**.

**The times are an hour off.** The Nexus computer is not on Central time (step A5).

**Is there a video?** Not yet for the Pegasus side: a recording needs a running Nexus, and the screens are the Job Schedule page you already know. Nexus has its own in-app help and narrated videos at `http://localhost:8080/help`, which cover its dashboard.

**How do I go back to the built-in scheduler?** 1) In `secrets.json` remove the `Scheduler` block (or set `Provider` to `Internal`) and `Restart-Service SlsTestSite`. 2) `Enable-ScheduledTask -TaskPath '\Pegasus\' -TaskName 'Heartbeat'` and `[Environment]::SetEnvironmentVariable('Scheduler__Provider',$null,'Machine')`. 3) Pause or delete the **Pegasus ...** jobs in the Nexus dashboard. No Pegasus data changes: the schedule and the history stay.

**Where is this decided?** Requirements R-146 to R-152 and question Q-171 in the project documents.
