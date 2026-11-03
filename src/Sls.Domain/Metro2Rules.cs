namespace Sls.Domain;

/// <summary>Metro 2 data a lender and program need before loans can be credit reported.</summary>
public static class Metro2Rules
{
    /// <summary>Metro 2 portfolio types: C line of credit, I installment, M mortgage, O open, R revolving.</summary>
    public static readonly string[] PortfolioTypes = ["C", "I", "M", "O", "R"];

    /// <summary>
    /// The lender fields a reporting program needs (business decision 2026-11-02): identification
    /// number, reporter phone, program date and at least one bureau program ID. Reporter name and
    /// address fall back to the lender's own name and address.
    /// </summary>
    public static List<string> MissingLenderFields(Lender lender)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(lender.Metro2IdentificationNumber)) missing.Add("Metro 2 identification number");
        if (string.IsNullOrWhiteSpace(lender.Metro2ReporterPhone)) missing.Add("Metro 2 reporter phone");
        if (lender.Metro2ProgramDate is null) missing.Add("Metro 2 program date");
        if (new[] { lender.Metro2EquifaxProgramId, lender.Metro2ExperianProgramId, lender.Metro2TransUnionProgramId, lender.Metro2InnovisProgramId }
            .All(string.IsNullOrWhiteSpace))
            missing.Add("at least one bureau program ID (Equifax, Experian, TransUnion or Innovis)");
        return missing;
    }
}
