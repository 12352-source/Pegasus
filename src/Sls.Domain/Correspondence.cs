namespace Sls.Domain;

/// <summary>The one mail server all lenders share. Single row (Id 1).</summary>
public class EmailServerSetting : AuditableEntity
{
    public const int SingletonId = 1;

    public int EmailServerSettingId { get; set; } = SingletonId;
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 587;
    public bool UseTls { get; set; } = true;
    public string? Username { get; set; }

    /// <summary>Name of the password in the vault (test/prod). The password itself is not stored here.</summary>
    public string? PasswordSecretName { get; set; }
    /// <summary>Development only, until the vault is set up. Write-only from the UI.</summary>
    [Sensitive] public byte[]? PasswordEncrypted { get; set; }

    public string FromAddress { get; set; } = "";
    public string? FromDisplayName { get; set; }
    public string? ReplyToAddress { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>An email (subject/body with {merge fields}) or a letter (hot-fielded PDF).</summary>
public class CorrespondenceTemplate : AuditableEntity
{
    public string TemplateCode { get; set; } = "";
    public string Channel { get; set; } = CorrespondenceChannels.Email;
    public string? Description { get; set; }
    public string? Subject { get; set; }
    public string? Body { get; set; }
    public byte[]? PdfTemplate { get; set; }
    public string? PdfFileName { get; set; }
    public int Version { get; set; } = 1;
    public bool IsActive { get; set; } = true;
}

/// <summary>A filled, flattened letter exactly as produced.</summary>
public class GeneratedLetter : AuditableEntity
{
    public int GeneratedLetterId { get; set; }
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
    public int PersonId { get; set; }
    public Person Person { get; set; } = null!;
    public string TemplateCode { get; set; } = "";
    public CorrespondenceTemplate Template { get; set; } = null!;
    public int TemplateVersion { get; set; }
    public int? LoanDelinquencyActionId { get; set; }
    public LoanDelinquencyAction? DelinquencyAction { get; set; }
    public int PersonAddressId { get; set; }
    public PersonAddress PersonAddress { get; set; } = null!;

    public DateTime GeneratedAtUtc { get; set; }
    public byte[] PdfContent { get; set; } = [];
    public string PrintStatus { get; set; } = PrintStatuses.Ready;
}
