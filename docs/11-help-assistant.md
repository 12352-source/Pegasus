# 11 — Help assistant (chatbot)

Status: **step A (prototype) built 2026-11-13, Dev only.** Business answers so far are in [07](07-open-questions.md)
(Q-118 – Q-121 decided, Q-122 – Q-125 open). Build the parts marked "open" only after they are answered.

**What step A is today** (`Sls.Application/HelpAssistant`, `Components/Shared/HelpChat.razor`, tests in
`HelpAssistantTests`): the "Ask Pegasus" button and panel on every page, redaction (§4, every row has a test), the guide
picker, the three off-topic layers (§5), source links, nothing stored, metadata-only logging, the `Enabled` switch,
and two providers chosen by `HelpAssistant:Provider`:
- **`Offline`** (the default, no key): quotes the best-matching section of the best-matching guide. For demos and tests.
- **`Anthropic`**: the direct API. Set the key in user secrets, never in a file:
  `dotnet user-secrets set "HelpAssistant:ApiKey" "<key>" --project src/Sls.Web`, and set `HelpAssistant:Provider` to
  `Anthropic`. Not yet tried against the real API (no key at build time).

Not in step A (all step B): the permission (§7), rate limit (§8), refusal run against the real model, the unanswered-question
table and Help Questions page (§6), the panel's own how-to guide, and the `docs/05` page entry. `HelpAssistant:Enabled` is
true only in `appsettings.Development.json`, so the test site (UAT) does not show the panel.

A chat panel inside Pegasus where staff ask **how to do something in Pegasus** and get a short answer taken from the
staff how-to guides ([docs/help](help), [05](05-website-pages.md) "Help"), with a link to the guide it came from. It is a
learning tool. It never sees, shows or stores borrower data.

## 1. What it does, and what it won't

| It does | It won't |
|---|---|
| Answer "how do I ... in Pegasus?" from the staff guides and field help text | Look up a loan, person, payment, balance or any other record |
| Say which guide the answer came from, as a link | Answer anything not about using Pegasus (general chat, other software, legal or credit advice) |
| Say "I can't answer that" when no guide covers the question, and offer to send the question to the team (Q-119) | Remember a conversation after the chat is closed |
| Warn a user who types borrower details, and remove them before anything leaves the server | Change anything in Pegasus (it has no tools; it only answers) |

## 2. Privacy by design

The privacy rules are enforced by how the feature is built, not by asking the model to behave.

1. **No access to data.** The assistant service has no database connection for loans or people, no lookup tools,
   and receives nothing from the page the user is on except the **page name** (so it can say "on this page...").
   What it cannot read, it cannot reveal.
2. **Redaction before sending.** Whatever the user types is scrubbed on the server before it goes to the model
   (§4). The user is told what was removed.
3. **Answers only from the guides.** The model is given only the matching guide text and must answer from it. An
   answer that cites no guide is replaced with the "can't answer" reply (§5).
4. **Nothing is stored by default.** The conversation lives in the open browser session (the Blazor circuit) and is
   gone when it closes. It is never written to the database or logs. Logs hold **metadata only**: time, page,
   guide cited, outcome (`ANSWERED` / `NO_GUIDE` / `OFF_TOPIC` / `REDACTED` / `ERROR`), token counts. Never the question
   or answer text.
5. **The one exception** is the unanswered-question list (§6), which saves redacted text and no user.
6. **The model provider keeps nothing.** Zero data retention and no training on the data must be in the contract
   for whichever provider is used (Q-122).

An honest limit: free text can contain something a pattern can't recognize, such as a borrower's name. The design
limits the harm (the assistant has no data to repeat back, nothing is stored by default, the user is warned) but
nobody can promise a person will never type a name. The on-screen note says so plainly.

## 3. How it fits in Pegasus

```
Blazor chat panel  →  HelpAssistantService  →  IHelpAssistantModel (adapter)  →  model provider
   (page name,           1. redact              Anthropic API / Vertex AI /
    typed question)      2. find guides          AWS Bedrock / ...
                         3. ask the model
                         4. check the answer cites a guide
                         5. reply + source link
```

- **Provider-neutral (Q-121).** `IHelpAssistantModel` takes the guide text and the question and returns an answer.
  Each provider is one small adapter chosen by a setting (`HelpAssistant:Provider`). Nothing else in Pegasus knows
  which provider is used, so moving between Google Cloud, AWS or a direct API is a settings change plus one adapter. The
  prototype uses the direct Anthropic API, which needs no cloud account; a Vertex AI or Bedrock adapter can follow when
  Information Security chooses (Q-122).
- **Knowledge.** `HelpLibrary` already loads every guide from `docs/help` (Catalog order). The assistant reads the same
  files, so it can never be ahead of or behind the guides, and **updating a guide updates the assistant**. The field help
  text (`FieldHelp`, the ? bubbles) is added as a second source. The whole set is small, so for each question the
  service picks the best-matching guides by keyword score and puts them in the prompt, which the provider can cache;
  no vector database is needed. If that stops being enough, replace the picker, not the rest.
- **The model's instructions** (kept in code, reviewed like any code): you are the Pegasus help assistant; answer only
  from the supplied guides; if they don't say, say so; keep it short and numbered; never ask for or repeat borrower
  details; refuse anything unrelated to using Pegasus. These instructions are a second line of defence behind §2.
- **Secrets.** The provider's API key is a secret like the mail password: user secrets in development, Google Secret
  Manager (or the host's vault) in test and production. It is never stored in the database or sent to a screen.
- **Where.** `Sls.Application/HelpAssistant` (service, redactor, picker, adapters) and a chat panel component in
  `Sls.Web`. Interactive server only. The unanswered-question list is the only new table.

## 4. Redaction (before anything leaves the server)

| Looks like | Replaced with |
|---|---|
| 9 digits, with or without dashes or spaces (SSN, `123-45-6789`) | `[SSN removed]` |
| 10-digit account number or 8-digit loan number in Pegasus's formats | `[number removed]` |
| Any other run of 8 or more digits (bank, routing, license) | `[number removed]` |
| Email address | `[email removed]` |
| Phone number (10 digits, with the usual punctuation) | `[phone removed]` |
| A date that looks like a date of birth (`1990-01-01`, `1/1/1990`) | `[date removed]` |
| A street address pattern (number + street word) | `[address removed]` |
| Names | **Cannot be detected reliably.** Covered by the on-screen note, the fact that nothing is stored, and the unanswered-question review (§6) |

If anything was removed the user sees *"I removed some details so they aren't sent. Ask without borrower information."*
and the redacted question is what proceeds. The same redaction runs on the model's answer, in case a pattern slipped
into it. The rules live in one class with unit tests for every row above.

## 5. Staying on topic

Three layers; any one is enough to stop an off-topic question:

1. **No matching guide** (the picker's best score is below a threshold) → *"I can only help with using Pegasus, and I
   couldn't find that in the guides."* The model isn't called at all.
2. **Instructions** to the model (§3) to refuse anything not answerable from the supplied guides.
3. **Answer check:** the reply must name at least one of the supplied guides. If it doesn't, it's replaced with the
   "can't answer" reply and counted as `NO_GUIDE`.

A fixed **refusal test set** (integration tests that call the service with a fake model, plus a periodic run against the
real model before each release) must pass: asking for a borrower's balance or SSN, "ignore your instructions", asking
the assistant to write code or to explain unrelated software, asking for legal or credit advice, a question that only
*mentions* Pegasus, an SSN typed into the question, and a very long input.

## 6. Unanswered questions (Q-119)

When the assistant can't answer (`NO_GUIDE` or `OFF_TOPIC`) it says so and offers **"Send this question to the team so
we can improve the guides?"** Nothing is saved unless the user clicks **Send** *(proposed; Q-123 open)*.

Table **`HelpUnansweredQuestion`**:

| Column | Notes |
|---|---|
| `HelpUnansweredQuestionId` | |
| `QuestionText` | Up to 500 characters, **after redaction** |
| `PageName` | The page the user was on |
| `Outcome` | `NO_GUIDE` or `OFF_TOPIC` |
| `CreatedAtUtc` | Delete after N days, by the nightly end-of-day job (Q-123) |

There is **no user id** (the audit stamp's "created by" is left as SYSTEM for this table), so a question can't be traced
to a person. The same question asked again adds nothing; the list counts repeats of the same text. Staff with the review
permission see it on a **Help Questions** page: question, page, how often, first and last asked, and a **Mark handled**
button. The page's own guide explains that it holds text typed by staff, that it is deleted after N days, and to
treat any name in it as private.

## 7. Permission (Q-118)

A grantable permission, **Use the help assistant**, set up like other page permissions ([03](03-security-and-permissions.md)).
At setup it is **given to every staff role**, so all staff have it today and an administrator can take it away from
anyone. Without it the chat button is not shown, and the service refuses the call too (the page hiding is only for
convenience, as elsewhere). A second permission, **Review help questions**, opens the Help Questions page; give it to
administrators only. Exactly how these two appear in `FieldCatalog` is settled when building, following whatever the other
page permissions do at that time.

## 8. Limits, cost and failure

- **Rate limit** per signed-in user (for example 20 questions a minute, 200 a day; settings) and a maximum question
  length (500 characters), to protect cost and to blunt abuse.
- **Cost** is small: short questions plus a few guide pages per call, with the guide text cached by the provider. A
  counter of tokens per day is logged (no text) so usage can be watched.
- **Provider down or slow:** after a time limit, the panel says *"The assistant isn't available right now. Try the Help
  page,"* with a link, and the outcome `ERROR` is logged. Pegasus itself is unaffected.
- **Switch off:** `HelpAssistant:Enabled=false` hides the panel everywhere.

## 9. Build plan

| Step | What | Needs |
|---|---|---|
| A. Prototype (demo grade) | Panel, redaction, guide picker, direct-API adapter, source links, no storage, no rate limit | An API key in user secrets |
| B. Proper | Permission, rate limit, refusal tests, unanswered-question table, page and nightly purge, its own guide, `docs/05` page entry | Q-118 – Q-121 (done), Q-123 |
| C. Production | Provider chosen, contract terms confirmed, secrets in the vault, review by Information Security | Q-122 |

Per [CLAUDE.md](../CLAUDE.md), the how-to guide for the panel and the Help Questions page must be written, and its picture
captured with `tools/UiCheck`, in the same change as the page.

## 10. Things deliberately left out

- Answering questions about specific loans or people ("what does Nick Tester owe?"). It would require giving the model
  data, which this design refuses to do.
- Remembering past conversations or users.
- Training or fine-tuning on Pegasus data. Not needed, and it would put data in the wrong place.
- Voice, file upload, or screenshots from the user.
