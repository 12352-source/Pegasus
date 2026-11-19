# SCRA Checks

This page asks the Department of Defense which borrowers are on active duty, for the Servicemembers Civil Relief
Act (SCRA). Pegasus makes a **request file**; you upload it on the DoD's SCRA website (run by the Defense
Manpower Data Center, DMDC), download the **return file** DMDC sends back, and load it here. Each borrower's
answer is saved and shown on the **People** page.

![The SCRA Checks page with a check's results](images/scra-checks.png)

> **A match doesn't start the SCRA benefit.** The 6% interest cap and the stop on late fees start when the
> servicemember asks, in writing with a copy of their orders. A match tells you who may be eligible, and the
> DMDC certificate ID can be kept as proof of service.

## Before you start

- You need to see the **SCRA Check** fields to open the page. Ask an administrator if it's missing.
- To make and download a request file you need **SCRA Check › Add new records**, and also permission to view
  **Person › SSN**, because the file holds full SSNs.
- To load a return file you need **SCRA Check › Status** set to **U**.
- You need a login for the DMDC SCRA website.

## Who is sent

Every person who is the **borrower** on a loan that is **ACTIVE**, or on one paid off within the last 365 days
(an administrator can change this on the **Settings** page: **SCRA check: days after payoff**). Cosigners and
references aren't sent: only the borrower qualifies for SCRA. Each borrower is sent once, however many loans they
have. DMDC is asked about their status **on the day the file is made**.

## How to make and send a request file

1. In the left menu, open **Servicing** and click **SCRA Checks**.
2. Click **Make a request file**, then **Yes, make it**. You see *"Check ... made: ... borrowers in 1 file(s)."*
   Borrowers with no SSN on file are listed below that message: they couldn't be sent.
3. In the check's row, click **Request file**. A text file named like *SCRA_REQ_000012_1_of_1.txt* is saved.
   A very large check is split into several files (**Request file 1 of 2**, **2 of 2**): download and upload each one.
4. Upload the file on the DMDC SCRA website, as a multiple-record request.
5. **Delete the file from your computer.** It holds full SSNs. Each download is recorded as viewing those SSNs.

## How to load the return file

1. Download the return file from the DMDC SCRA website when it's ready.
2. On this page, in the check's row, click **Load return file** and choose the file.
3. You see *"Return loaded into check ...: ... records, ... saved. ... military, ... errors."* Any record that
   couldn't be saved is listed under it, for example *"... the SSN doesn't match the borrower's"* or *"... isn't
   in check ... (borrower not found)"*.
4. **Delete the return file from your computer.** It holds full SSNs too.

Once a return is loaded, the request file can't be downloaded again. If DMDC sends the answers in several files,
load each into the same check. Loading the same file twice changes nothing.

## How to read the results

Click **Results** in a check's row. The summary counts how many were sent and how many came back **Military**,
**No record of service**, **Unknown** or **Error**, and how many haven't come back yet.

Under **Show**, choose **Military** (the first choice), **Errors**, **Not returned yet** or **Everyone**. For each
borrower you see:

- **Active / left / call-up**: DMDC's three answers, **Y**, **N** or **Z** (DMDC can't tell): on active duty on
  the status date, left active duty within 367 days before it, and notified of a future call-up.
- **Active duty** and **Call-up**: the start and end dates DMDC gave.
- **Component**: the service component code. **Certificate**: DMDC's certificate ID.
- **Began after loan opened**: **Yes** if the active duty started after the borrower's first loan opened. SCRA
  covers service that began after the loan opened.

Click a name to open the person. Their **Details** tab shows the latest answer under **Department of Defense SCRA
check**.

## How to download the results

- **Download PDF**: the summary, the military matches and the errors.
- **Results (CSV)**: every borrower in the check, for Excel.

SSNs show only the last 4 digits in both.

## Good to know

- This replaces HELMS's SCRACERT and SCRARETURN jobs. The files are laid out the same way.
- Neither file is saved in Pegasus, because both hold full SSNs. Pegasus saves who was in each check and DMDC's
  answers.
- The meaning of each **match code** and **error code** is as DMDC sends it. Check DMDC's file guide if you need it.
