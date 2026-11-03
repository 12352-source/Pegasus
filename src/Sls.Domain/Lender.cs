namespace Sls.Domain;

public class Lender : AuditableEntity
{
    public int LenderId { get; set; }
    public string LenderCode { get; set; } = "";
    public string LenderName { get; set; } = "";

    public string CountryCode { get; set; } = "US";
    public string? AddressLine1 { get; set; }
    public string? AddressLine2 { get; set; }
    public string? AddressLine3 { get; set; }
    public string? City { get; set; }
    public string? StateProvince { get; set; }
    public string? PostalCode { get; set; }

    public string? StaffContactPhone { get; set; }
    public string? BorrowerCallCenterPhone { get; set; }

    public string? AchRoutingNumber { get; set; }
    [Sensitive] public byte[]? AchAccountNumber { get; set; } // encrypted

    /// <summary>Rate reduction for ACH borrowers, in percent (0.25 = 0.25%). 0 = none.</summary>
    public decimal AchRateDiscount { get; set; }

    // Metro 2 Header Record fields. Required only when one of the lender's programs reports.
    public string? Metro2EquifaxProgramId { get; set; }
    public string? Metro2ExperianProgramId { get; set; }
    public string? Metro2TransUnionProgramId { get; set; }
    public string? Metro2InnovisProgramId { get; set; }
    public string? Metro2ReporterName { get; set; }
    public string? Metro2ReporterAddress { get; set; }
    public string? Metro2ReporterPhone { get; set; }
    public string? Metro2IdentificationNumber { get; set; }
    public DateOnly? Metro2ProgramDate { get; set; }
    public DateOnly? Metro2ProgramRevisionDate { get; set; }

    // NACHA (ACH debit file) settings (R-24 – R-26). Needed before the lender's first ACH file.
    public string? AchImmediateDestination { get; set; }      // receiving bank's routing number, 9 digits
    public string? AchImmediateDestinationName { get; set; }
    public string? AchImmediateOrigin { get; set; }           // up to 10; padded with leading spaces in the file
    public string? AchImmediateOriginName { get; set; }
    public string? AchOriginatingDfiId { get; set; }          // 8 digits
    public string? AchCompanyName { get; set; }
    public string? AchCompanyId { get; set; }
    public string? AchCompanyEntryDescription { get; set; }
    public string? AchCompanyDiscretionaryData { get; set; }
    public string AchServiceClassCode { get; set; } = AchServiceClasses.DebitsOnly;
    public string AchStandardEntryClass { get; set; } = AchEntryClasses.Ppd;
    /// <summary>Add an offsetting credit to the lender's own ACH account in each file.</summary>
    public bool AchBalancedFile { get; set; }
    public bool AchSendPrenotes { get; set; }
    /// <summary>Banking days between a prenote and the first real debit. At least 3 (NACHA).</summary>
    public byte AchPrenoteWaitDays { get; set; } = NachaRules.MinimumPrenoteWaitDays;

    public List<LoanProgram> Programs { get; set; } = [];
}
