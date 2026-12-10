# How Pegasus protects sensitive data

Pegasus holds Social Security numbers, driver license numbers, bank account numbers, names and addresses. This guide
says, in plain words, how those are protected today, who can see them, and what is still planned before the system
goes live. It is written for staff, administrators, clients and reviewers. Nothing here is a promise about something
that isn't built: what is not done yet is listed under **What is still planned**.

## What is protected today

### Sensitive values are stored encrypted

- These are encrypted before they are saved in the database: **Social Security numbers, driver license numbers, bank
  account numbers, ACH file contents** and the **email server password**.
- The encryption is **AES-256-GCM** for every new key. A key made earlier keeps the method it was made with, so
  older data still opens.
- The keys themselves are kept in the database, and each one is locked with a **key ring certificate** (RSA, 3072
  bit). The certificate is kept in the server's certificate store. It is never in the program's code or in the
  source repository.
- To find a person by Social Security number without decrypting every record, Pegasus keeps a separate one-way
  fingerprint of the number (**HMAC-SHA256**). The secret used for it is kept outside the database and the code.

### Who can see them

- On every page, a Social Security number, driver license or bank account number shows **masked**, for example
  \*\*\*-\*\*-6789. To see the full value a person must have permission and click **Reveal**. **Each reveal is written to
  the audit log** with who, what and when.
- Permissions are checked **on the server** for every field and every save. Hiding a field on a page is only a
  convenience; a change to a field you may not edit is refused even if someone tries to send it another way.
- Full numbers are **never written to logs** and never shown in the job run log. The email password can be typed or
  replaced but is never shown again, even to administrators.
- The loan-load and account API **never returns** a full Social Security, driver license or bank account number.
- Changes to records are kept in a history that shows who changed what, and when.

### Sign-in and the connection

- Staff sign in with their **Nelnet account** (Microsoft Entra ID). The test copy uses Windows sign-in instead.
- The website is served over **HTTPS**. Every page also tells the browser not to let another site show Pegasus
  inside a frame, and not to guess file types.
- An administrator can limit the website to certain **networks** (a staff IP range). A request from anywhere else
  gets a plain "forbidden" page before sign-in.
- **Email is sent only over TLS.** The Email Server Settings page refuses to save with the secure connection off,
  and a send refuses to go out without it. The one exception is a mail catcher on the same computer, used only
  while developing.

### Printed letters and files

- Bills and repayment disclosures are written as PDFs to a **print folder**. They contain names, addresses and
  amounts, **never a full Social Security number**.

### Checked

- The system had a full security review on 2026-11-06 (sign-in, permissions, files, browser side, and a scan of
  every software package for published problems). Nothing critical was found, and what was found was fixed. The
  package scan is repeated before each release.

## What is still planned (not done yet)

These are written in the requirements (R-141 to R-144) and are to be settled with Nelnet Information Security
before go-live:

- **The database connection will check the server's certificate.** Today the connections from the test and
  development copies to the database server trust it without checking.
- **Key protection will move to a cloud key service** (AWS KMS) with a set rotation plan, replacing the
  self-signed certificate used today.
- **The database will be encrypted at rest** (on AWS, with the database's own storage encryption). The current test
  database server has no built-in database encryption; the sensitive fields above stay encrypted by Pegasus either
  way.
- **The print folder:** who may read it and how long the PDFs are kept will be set with Information Security.
- **Minimum standards.** Information Security's minimum TLS version, key rotation period, evidence they need and
  any review or penetration test are still to be confirmed.
- Also before go-live: limits on how fast and how large a request the loan-load API accepts, and sign-in locked to
  Nelnet's own Microsoft tenant.

The test copy uses a self-signed HTTPS certificate, so a browser may warn about it. The live system will use a
proper one. The test server's Windows version also tops out at TLS 1.2.

## Questions people ask

**Is the whole database encrypted?**
Not yet. The sensitive fields are encrypted by Pegasus itself. Encrypting the whole database is planned for the
live system on AWS (see above).

**Can an administrator see a full Social Security number?**
Only with permission to, and only by clicking **Reveal**, which is logged. Administrators cannot read the email
password or the encryption keys in Pegasus.

**What if someone copies the database?**
The sensitive fields are unreadable without the key ring certificate, which is not stored in the database. Other
data, such as names and amounts, is not encrypted by Pegasus itself until the database is encrypted at rest.

**Does this cover Nexus?**
No. Nexus is a separate program. Its sign-in, API key and settings are in the guide **Using NexusOrchestrator as the
scheduler**.

**Who do I tell if I think something is wrong?**
Tell a Pegasus administrator and your Information Security contact right away. Do not paste a full Social Security,
driver license or bank account number into a message, note or ticket.
