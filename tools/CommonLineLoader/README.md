# CommonLineLoader

Stand-alone demo tool (not part of Pegasus, not in the solution). Reads a NCHELP **CommonLine 4 Application Send**
file, builds the Pegasus **add-loan JSON** ([docs/04-loan-load-api.md](../../docs/04-loan-load-api.md)) and POSTs it to
`/api/v1/loan-loads`. It talks to Pegasus only through the public API, like any outside system.

```powershell
# one-time: make a key for it (shown once)
dotnet run --project src/Sls.Api -- --create-api-key "CommonLine loader" --agency TXHEF
$env:PEGASUS_API_KEY = "sls_..."

cd tools\CommonLineLoader
dotnet run -- --dry-run samples\demo-applications.txt                  # show the JSON, send nothing
dotnet run -- --url https://localhost:7180 samples\demo-applications.txt
dotnet run -- --shift-to-today samples\demo-applications.txt           # sample dates are in 2025; this moves them to now
dotnet run -- --watch C:\cl4-inbox                                     # drop a file in the folder and watch it load
```

Re-sending a file is safe: loans already loaded come back as `DUPLICATE`.

## What is read from the file

| Pegasus | CommonLine 4 |
|---|---|
| `sourceLoanId` | @1 CommonLine Unique Identifier (206, 17) |
| borrower name, SSN, DOB, address, phone | @1 (4, 39, 51, 52, 178, 61–161, 162) |
| driver license | @1 state (553) and number (555); `N/A` is ignored |
| `originalPrincipalAmount` | @1 Alt Loan Approved (509), else Certified (468), else Requested (188); whole dollars |
| `loanOpenDate` | @1 Borrower Signature Date (198), else Loan Period Begin (355) |
| `interestStartDate` | @1 Recommended Disbursement Date 1 (412), else Loan Period Begin |
| email | @7 E-mail Address (9) |
| references (up to 3) | @5 Reference 1 and 2 |
| lender and loan type | **@2 PG record**, else `routing.json` (below) |
| cosigner, payment terms | not in the file; Pegasus makes up the payment terms (Q-88) |

## Choosing the lender and loan type

CommonLine has no field for Pegasus's lender and loan type codes. The loader looks, in order, at:

1. A **@2 record we define**: vendor `HNET`, layout `PG`. One per application, after its @1:

   | Position | Length | Content |
   |---|---|---|
   | 1 | 2 | `@2` |
   | 3 | 4 | `HNET` |
   | 7 | 2 | `PG` |
   | 9 | 12 | Pegasus lender code (e.g. `DEMO`) |
   | 21 | 12 | Pegasus loan type code (e.g. `DEMOFIX`) |
   | 880 | 1 | `*` |

   The existing `@2HNET01` record the HELMS sender writes is left alone.
2. `routing.json`: matches the @1 Lender ID (488) and Alternative Loan Program Type Code (670).

A loan with neither is not sent, and the loader says why.
