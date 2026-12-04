# 03 — Security and Permissions

## Sign-in

- ✅ Users sign in with their Nelnet account through **Microsoft Entra ID** (Nelnet's Active Directory in the
  cloud). This works the same whether the site is hosted on AWS or anywhere else. It needs an Entra
  **app registration** from Nelnet's identity team (Q-52). Its Tenant ID and Client ID go in the `AzureAd`
  settings.
- On developer machines, `Authentication:Mode = Development` signs everyone in as the developer's Windows
  account (`US\jkalasinski`). The site refuses to start in this mode outside the Development environment, and
  ✅ (2026-11-03) it **only answers requests from the developer's own computer**: anyone else gets a 403
  explaining why, so the developer's access can't be shared by accident. Detailed error pages are shown only
  in this mode.
- ✅ (2026-11-03) **Windows sign-in**, a stopgap until Entra ID exists: `Authentication:Mode = Windows` signs
  each visitor in with their own Windows account (Kerberos, or NTLM where Kerberos isn't set up), for sharing a
  test copy on the Nelnet network. Users must be added by their Windows name, `US\jdoe`, not `jdoe@nelnet.net`.
  This mode has no AD object ID, so accounts are matched by name only: don't use it for real data. Steps are in
  the README ("Test copy on helmsdev02"). The helmsdev02 test copy always uses this mode.
- A signed-in user can do nothing unless they also have an **active AppUser** row. Anyone else sees a "You don't
  have access yet" page.
- **Matching an account to an AppUser:** by AD object ID. A new user is added by sign-in name (e.g.
  `jdoe@nelnet.net`) and matched by that name on their first sign-in. Their object ID is then saved, so a
  different person who later gets the same name can't inherit the account.

## AppUser

| Column | Type | Notes |
|--------|------|-------|
| `UserId` | int identity PK | |
| `AdObjectId` | uniqueidentifier | The AD/Entra object GUID. This is the "Active Directory pointer"; it stays the same if the user's name changes |
| `AdLogin` | nvarchar(100) | e.g. `NELNET\jdoe`, for display |
| `DisplayName` | nvarchar(100) | |
| `IsActive` | bit | |
| `IsAdmin` | bit | Can maintain users and permissions |

## Lender access per user ⚠ (R-91, proposed 2026-11-17; Q-142)

Today a user's access is by **field and record type only**: anyone who may see loans sees every lender's loans.
The business wants a user **limited to certain lenders**. Proposed: **UserLender** (`UserId`, `LenderId`), edited
on the Users page. **No rows = every lender** (so existing users keep their access). When a user has rows,
every query for loans, people, billing groups, payments, bills, disclosures, SCRA checks and reports is
filtered to those lenders in **one place** (a query filter on the data context, so a page can't forget it), and the
field permissions still apply on top. Nightly jobs and SYSTEM are never limited. What counts as visible for a
person with loans at two lenders, and the reference tables, are Q-142. Nothing is built until it is answered.

## Field-level permissions

The request asks for N / I / U on **every field, one field at a time**. There are about 100 fields, so
these are stored as **rows**, not as 100 columns on the user table:

### UserFieldPermission
| Column | Type | Notes |
|--------|------|-------|
| `UserId` | int FK | |
| `EntityName` | varchar(50) | e.g. `Loan` |
| `FieldName` | varchar(50) | e.g. `PrincipalBalance` |
| `Access` | char(1) | `N` none, `I` inquiry (view only), `U` update |

Primary key: (`UserId`, `EntityName`, `FieldName`). **No row means `N`.** Access is denied unless
someone grants it.

### Permission templates (recommended) ⚠
Stored in **PermissionTemplate** (name, description) and **PermissionTemplateField** (entity, field, access).
Setting 100 fields one at a time for every new hire is slow and leads to mistakes. Admins can define
**templates** (for example "Call Center Rep", "Payment Processor", "Supervisor") and apply one to a user.
The template copies its settings onto the user's rows, and the admin can then adjust single fields.
The user's own rows always decide what they can do.

### Record-level actions
Some actions are about whole rows, not single fields. These are stored as special field names:

| EntityName | FieldName | Meaning when `U` |
|------------|-----------|------------------|
| any | `_Create` | Can add new rows |
| any | `_Delete` | Can delete rows (not available for payments; they are reversed with the Is Reversed field) |

### Maximum access per field ✅
Some fields can never be updated, whatever a user is granted. The grid disables those options, and the
server caps them:

| Fields | Most a user can have |
|--------|---------------------|
| Keys, account numbers, loan numbers, source loan ID, payment total, created/updated columns | I |
| Set when the record is added, then fixed: lender code (Q-56), loan type code, a program's lender, and the link from a late schedule step or rate entry to its parent | I (anyone with `_Create` fills them in when adding) |
| Payments (they're reversed, never edited) | I, except **Is Reversed** = U (reversing a payment) |
| Monthly bills and their loan rows (Q-97; made by the billing run) | I, except **Print Status** = U. Re-making a bill needs Billing Statement `_Create` |
| Group payments (Q-96) | I, except **Is Reversed** = U (reverses every piece). Posting one needs `_Create` on both Group Payment and Payment |
| A billing group's borrower and lender; a loan's payment method and ACH details while it's in a group (Q-96) | I. Set when the group is added. The loan's copies follow the group. A loan joins or leaves a group through **Loan › Billing Group** = U |
| Person notes (Q-66: permanent) | I. Staff with `_Create` add notes; nobody can edit them |
| Loan load batch log (Q-80) | I. `_Create` = U allows keying loans in on the Loan Entry page, which adds the loan and its people as the API would |
| Loan balances and due dates (Q-59): original amount, principal, interest accrued and paid, late fees, last accrual and paid dates, next due date, due day, partial payment, days and amount past due, first delinquency date, ACH discount applied | I. They change through payments, reversals and nightly jobs |
| A loan's lender and program | I. Fixed once the loan is loaded |
| Delinquency actions, credit report history, Metro 2 files, generated letters (written by jobs) | I, except call outcome fields and letter **Print Status** = U |
| Transaction journal, balance snapshots and cash/non-cash runs (Q-83; written by jobs and posting) | I. Nobody can add, change or delete them by hand |
| Cash/non-cash advices | I, except **Status** and **Review Note** = U (marking an advice reviewed) |
| `_Delete` on payments, person notes and job-written records | N |
| Everything else | U |

The list of fields is built automatically from the data model, so a new column appears on the grid without
extra work. Permission changes reach a user's open session within one minute.

**Adding a record.** `_Create` lets a user fill in every field of the new record: there's no existing data
to protect yet. Field-level N / I / U applies from then on.

## How permissions are enforced

1. **Page / screen.** Fields with `N` are not shown at all. `I` fields are shown read-only. `U` fields can be edited.
   A page with no visible fields is removed from the menu.
2. **Server (the authoritative check).** Every request that saves data is checked field by field. If a user
   sends a change to a field they don't have `U` on, the whole save is rejected and the attempt is logged.
   Read requests leave out `N` fields from the data sent back.
3. **Sensitive fields.** SSN, driver license and ACH account numbers have an extra rule: even users with
   `I` see them masked, and must click **Reveal** to see the full value. Each reveal is written to the audit log.
4. **System-maintained data.** Credit report history, Metro 2 files and automatic delinquency actions are
   written only by scheduled jobs. Users can be given at most `I` on them. The one exception is call outcomes,
   which staff record.
5. **Mail server password.** In test and production it lives in the **password vault**: AWS Secrets Manager
   on AWS (to confirm with Information Security, Q-47).
   The database stores only the secret's name. In development it's encrypted in the database with
   ASP.NET Core Data Protection. Either way, it can be entered or replaced, but it is never sent back to a
   screen or written to a log, even for admins.
6. **Users page.** Only `IsAdmin` users can open it. Admins can't change their own permissions.

## Encryption keys (until Phase 9) ✅ (2026-11-03)

Sensitive values are encrypted with ASP.NET Core Data Protection. Its keys are kept in the
`DataProtectionKeys` table, each one encrypted with the **key ring certificate** (self-signed, RSA, made by
`deploy/new-keyring-certificate.ps1`). The certificate's thumbprint is the setting
`DataProtection:CertificateThumbprint`; the certificate itself, with its private key, is only in:

- the developer's personal certificate store (CurrentUser\My), and
- helmsdev02's machine store (LocalMachine\My), readable only by administrators and the test site's service
  account.

Its exported `.pfx` file is only for moving it between those two, is protected by a password, and is deleted
once imported. It is never put in the repo. Outside the Development environment the site refuses to start
without the certificate, rather than quietly making keys only it can read.

### Algorithms and transport (2026-12-04, R-139 – R-144, Q-170)
- **Stored sensitive values** (SSN, driver license, bank account numbers, ACH file contents, the mail password): Data Protection with **AES-256-GCM** for new keys (named in `DependencyInjection.KeyAlgorithms`; keys made before keep their algorithm and still open). The keys are protected by the RSA 3072-bit key ring certificate above. The SSN search key is a separate HMAC-SHA256.
- **Email** must use TLS; the Email Server Settings page and the send itself refuse otherwise, except to `localhost` / `127.0.0.1` / `::1` (R-140).
- **Staff IP range** (R-145, built 2026-12-04): `Security:StaffIpRanges` lists the networks the staff website answers; any other address gets a plain 403 before sign-in. A site setting (docs/12), so an administrator account can't widen it. Behind a load balancer set `Security:TrustedProxies` too. The API for the originating system is not covered.
- **Before go-live:** the database connection verifies the server certificate (R-141); key protection moves to AWS KMS with rotation (R-142); the database is encrypted at rest (R-143); the print folder's access and retention are set (R-144). Minimum standards from Information Security: Q-170.

## Loan load API

The originating system is a machine, not a person, so it isn't an AppUser. ✅ It signs in with its own API
key (an **ApiClient**; see [04-loan-load-api.md](04-loan-load-api.md)). Records it creates show the **SYSTEM**
user (1) as the creator, and the batch log records which API client sent them. Field permissions don't apply
to it: the load's own validation decides what it may save.

**Account access** ✅ (Q-101, R-49 – R-53). Each key has switches (load loans, view accounts, update contact,
change ACH); a key without the switch gets `403`. A key only reaches loans whose `SourceAgencyCode` is its own
agency, and the people on them; anything else is `404`, so a caller can't learn what other agencies have on file.
Changes are **not** saved as SYSTEM (which skips the permission check). Each key has its **own AppUser**, made
with the key: inactive, so it can't sign in to the website, and with no field permissions. The API makes it the
current user for the request, and each change allows exactly the fields it touches through `SaveAllowances`, so
`PermissionGuard` still refuses anything else in the save. The audit history shows "API: <key name>" as who made
the change. Replies never include an SSN, driver license or full bank account number. While a person has an open or confirmed identity theft claim, the API refuses every change to them (Q-102). Administrators add keys, set their switches and switch them off on the **API Clients** page; a key's own user is hidden from the Users page, and sign-in names starting `API:` can't be added there.

**SSN matching key.** `Person.SsnHmac` is an HMAC-SHA256 of the 9-digit SSN, keyed by the secret
`Security:SsnHmacKey` (base64, at least 32 bytes). In development it's a .NET user secret; in test and
production it comes from AWS Secrets Manager. It must never change once people are loaded (every stored
hash would stop matching), and it is never kept in source code or the database.

## Security check ✅ (2026-11-06)

A review of the whole system (sign-in and permissions, injection and files, the browser side and settings) plus a
scan of every package for published vulnerabilities. Nothing critical was found. Fixed:

- **Packages:** `System.Security.Cryptography.Pkcs` and `.Xml` (12 High, 1 Moderate advisories, pulled in by Data
  Protection and Microsoft.Identity.Web) are pinned to 9.0.22 in Sls.Infrastructure. Re-check before each release:
  `dotnet list package --vulnerable --include-transitive`.
- **Browser headers** on every website response: `Content-Security-Policy: frame-ancestors 'none'` and
  `X-Frame-Options: DENY` (no other site may show Pegasus in a frame, so a hidden frame can't trick a signed-in
  user into clicking), `X-Content-Type-Options: nosniff` and `Referrer-Policy: same-origin`.
- **Print file names:** lender codes allow only letters, digits, `-` and `_`, and a bill or disclosure whose file
  name would land outside the print folder is held instead (`PrintFiles.PathIn`).
- **Template PDFs:** a form field's parent chain is followed at most 32 levels, so a crafted PDF can't hang the site.
- **Help guides:** raw HTML in a guide is shown as text, and only relative, `http(s)` and `mailto` links are kept.
- **Spreadsheet downloads:** values starting with a tab or carriage return are also kept from being read as a formula.
- **Admin pages:** listing users, permissions and templates re-checks that the caller is still an active
  administrator (permissions are cached for a minute), not only when the page opens.
- **Loan load person matching (Q-99):** an SSN match also needs the name or date of birth, and the reply no longer
  says whether the person already existed ([04](04-loan-load-api.md)).

Still to do before going live: rate limiting and a smaller request size on the loan load API; Entra ID locked to
Nelnet's single tenant; the RDS connection checking the server certificate (no `TrustServerCertificate`);
a separate development database, so developers can't act as other users on the shared test site.
