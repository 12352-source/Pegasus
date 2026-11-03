using Sls.Application.LoanLoad;
using Sls.Application.Security;
using Sls.Domain;

namespace Sls.Application.Tests;

public class PermissionTests
{
    private static PermissionSet With(params (string Entity, string Field, string Access)[] grants) =>
        new(7, false, grants.ToDictionary(g => new FieldKey(g.Entity, g.Field), g => g.Access));

    [Fact]
    public void No_row_means_no_access()
    {
        var set = With();
        Assert.Equal(AccessLevels.None, set.Access(nameof(Loan), nameof(Loan.PrincipalBalance)));
        Assert.False(set.CanView(nameof(Loan), nameof(Loan.PrincipalBalance)));
    }

    [Fact]
    public void Granted_levels_are_returned()
    {
        var set = With((nameof(Loan), nameof(Loan.PrincipalBalance), AccessLevels.Inquiry),
                       (nameof(Loan), nameof(Loan.PaymentMethod), AccessLevels.Update));
        Assert.True(set.CanView(nameof(Loan), nameof(Loan.PrincipalBalance)));
        Assert.False(set.CanUpdate(nameof(Loan), nameof(Loan.PrincipalBalance)));
        Assert.True(set.CanUpdate(nameof(Loan), nameof(Loan.PaymentMethod)));
    }

    [Theory]
    [InlineData(nameof(Loan), nameof(Loan.LoanNumber))]                    // assigned by the system
    [InlineData(nameof(Person), nameof(Person.AccountNumber))]
    [InlineData(nameof(Payment), nameof(Payment.TotalAmount))]             // calculated
    [InlineData(nameof(Payment), nameof(Payment.PrincipalAmount))]         // payments are never edited
    [InlineData(nameof(Loan), nameof(Loan.UpdatedByUserId))]               // standard column
    [InlineData(nameof(LoanCreditReportHistory), nameof(LoanCreditReportHistory.AccountStatusCode))] // written by jobs
    [InlineData(nameof(Lender), nameof(Lender.LenderCode))]                // fixed once the record is added
    [InlineData(nameof(LoanProgram), nameof(LoanProgram.LoanTypeCode))]
    [InlineData(nameof(LoanProgram), nameof(LoanProgram.LenderId))]
    [InlineData(nameof(VariableRateEntry), nameof(VariableRateEntry.VariableRateScheduleId))]
    public void Update_is_capped_to_inquiry_on_read_only_fields(string entity, string field)
    {
        var set = With((entity, field, AccessLevels.Update));
        Assert.Equal(AccessLevels.Inquiry, set.Access(entity, field));
    }

    [Theory]
    [InlineData(nameof(Payment), nameof(Payment.IsReversed))]
    [InlineData(nameof(LoanDelinquencyAction), nameof(LoanDelinquencyAction.Outcome))]
    [InlineData(nameof(GeneratedLetter), nameof(GeneratedLetter.PrintStatus))]
    public void Staff_updatable_exceptions_allow_update(string entity, string field) =>
        Assert.Equal(AccessLevels.Update, FieldCatalog.MaxAccess(entity, field));

    [Fact]
    public void Unknown_fields_are_always_denied()
    {
        var set = With(("Loan", "NoSuchField", AccessLevels.Update));
        Assert.Equal(AccessLevels.None, set.Access("Loan", "NoSuchField"));
    }

    [Fact]
    public void Internal_and_admin_only_data_is_not_on_the_grid()
    {
        Assert.False(FieldCatalog.Contains(new(nameof(Person), nameof(Person.SsnHmac))));
        Assert.False(FieldCatalog.Contains(new(nameof(Loan), nameof(Loan.RowVersion))));
        Assert.Null(FieldCatalog.Find(nameof(AppUser)));
        Assert.Null(FieldCatalog.Find(nameof(EmailServerSetting)));
    }

    [Fact]
    public void Record_level_actions_follow_the_entity_kind()
    {
        Assert.Equal(AccessLevels.Update, FieldCatalog.MaxAccess(nameof(Loan), FieldCatalog.CreateField));
        Assert.Equal(AccessLevels.Update, FieldCatalog.MaxAccess(nameof(Payment), FieldCatalog.CreateField));
        Assert.Equal(AccessLevels.None, FieldCatalog.MaxAccess(nameof(Payment), FieldCatalog.DeleteField));
        Assert.Equal(AccessLevels.None, FieldCatalog.MaxAccess(nameof(Metro2File), FieldCatalog.CreateField));
    }

    [Fact]
    public void Person_notes_can_be_added_but_never_changed_or_deleted()
    {
        Assert.Equal(AccessLevels.Update, FieldCatalog.MaxAccess(nameof(PersonNote), FieldCatalog.CreateField));
        Assert.Equal(AccessLevels.None, FieldCatalog.MaxAccess(nameof(PersonNote), FieldCatalog.DeleteField));
        Assert.Equal(AccessLevels.Inquiry, FieldCatalog.MaxAccess(nameof(PersonNote), nameof(PersonNote.NoteText)));
        Assert.Equal(AccessLevels.Inquiry, FieldCatalog.MaxAccess(nameof(PersonNote), nameof(PersonNote.LoanId)));
        Assert.Equal("People", FieldCatalog.Find(nameof(PersonNote))!.Page);
    }

    [Fact]
    public void Pages_are_visible_only_with_a_visible_field()
    {
        var set = With((nameof(Lender), FieldCatalog.CreateField, AccessLevels.Update));
        Assert.False(set.CanViewPage("Lenders")); // record actions alone don't show a page
        set = With((nameof(Lender), nameof(Lender.LenderName), AccessLevels.Inquiry));
        Assert.True(set.CanViewPage("Lenders"));
        Assert.False(set.CanViewPage("Loans"));
    }

    [Fact]
    public void The_loan_entry_page_is_opened_by_its_add_permission_alone()
    {
        Assert.Equal(AccessLevels.Update, FieldCatalog.MaxAccess(nameof(LoanLoadBatch), FieldCatalog.CreateField));
        Assert.Equal(AccessLevels.None, FieldCatalog.MaxAccess(nameof(LoanLoadBatch), FieldCatalog.DeleteField));
        Assert.Equal(AccessLevels.Inquiry, FieldCatalog.MaxAccess(nameof(LoanLoadBatch), nameof(LoanLoadBatch.LoadedCount)));
        Assert.True(With((nameof(LoanLoadBatch), FieldCatalog.CreateField, AccessLevels.Update)).CanViewPage(FieldCatalog.LoanEntryPage));
        Assert.False(With((nameof(LoanLoadBatch), nameof(LoanLoadBatch.BatchId), AccessLevels.Inquiry)).CanViewPage(FieldCatalog.LoanEntryPage));
    }

    [Fact]
    public void Pasted_JSON_that_cant_be_read_is_described_without_repeating_its_values()
    {
        var ex = Assert.Throws<Sls.Application.Editing.ValidationException>(() =>
            LoanEntryService.ParseJson("""{ "batchId": "B1", "loans": [ { "principalBalance": "123-45-6789" } ] }"""));
        Assert.DoesNotContain("123-45-6789", ex.Message);
        Assert.Contains("loans[0].principalBalance", ex.Message);

        Assert.Equal("B1", LoanEntryService.ParseJson("""{ "batchId": "B1", "loans": [ { "sourceLoanId": "X" } ] }""").BatchId);
    }

    [Fact]
    public void Humanize_splits_words() =>
        Assert.Equal("Ach Routing Number", FieldCatalog.Humanize("AchRoutingNumber"));
}
