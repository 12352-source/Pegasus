# Deferred Loans Report

The Deferred Loans report lists every loan that is in a deferment and says what each one is waiting for. Use it to make sure no deferred loan is
forgotten, and to find the ones that need your attention before repayment can start.

## Before you start

- You need to see the **Loan Deferment** fields for the report to be in the Reports menu. Ask an administrator if it isn't there.

## How to read it

1. In the left menu, under Reports, click **Deferred loans**.
2. Each row is one deferred loan: the loan, its borrower, program and deferment type, when it was deferred, when **repayment starts**, the
   principal and the interest owed so far. Click the loan number to open it.
3. **Waiting for** says what happens next:
   - **Waiting: terms not made yet.** The nightly run makes the repayment terms a set number of days before the deferment ends (set on the
     Deferment Types page).
   - **Pending terms, disclosure queued.** The terms are made and tonight's letter run makes the repayment disclosure.
   - **Pending terms, disclosure sent.** The borrower has the disclosure. Repayment starts the day after the deferment ends.
   - **Terms need review.** See below.
4. Loans that need attention are listed first. A loan whose repayment was due to start shows how many days ago.

## How to review terms that need review

The nightly run works out the payment and number of payments from the program's maximum payments and minimum payment. If it can't find an exact answer,
it makes the terms with the minimum payment, makes **no disclosure**, and the loan **stays deferred** until you review them.

1. Open the loan and click the **Payment terms** tab. The pending term is listed with the date repayment starts.
2. Change the payment or number of payments if needed. **Check** shows whether the terms pay off the loan.
3. Save the term. Saving makes a repayment disclosure, and repayment starts at the next nightly run on or after its start date.

Any change to pending terms makes a new repayment disclosure.

## Good to know

- Interest keeps adding up while a loan is deferred. It is never added to the principal.
- A deferred loan is not billed and gets no late fees, emails, letters or calls.
- Payments on a deferred loan are accepted and pay interest first. They don't end the deferment.
