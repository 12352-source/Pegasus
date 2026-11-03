using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sls.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "LoanNumberSeq",
                maxValue: 9999999L);

            migrationBuilder.CreateSequence(
                name: "PersonAccountNumberSeq",
                maxValue: 999999999L);

            migrationBuilder.CreateTable(
                name: "AppUsers",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AdObjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AdLogin = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsAdmin = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppUsers", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_AppUsers_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AppUsers_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AuditLog",
                columns: table => new
                {
                    AuditLogId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    TableName = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                    RecordKey = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                    FieldName = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: true),
                    OldValue = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    NewValue = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Action = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLog", x => x.AuditLogId);
                    table.CheckConstraint("CK_AuditLog_Action", "[Action] IN ('I', 'U', 'D')");
                });

            migrationBuilder.CreateTable(
                name: "CorrespondenceTemplates",
                columns: table => new
                {
                    TemplateCode = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Channel = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Subject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PdfTemplate = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    PdfFileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CorrespondenceTemplates", x => x.TemplateCode);
                    table.CheckConstraint("CK_CorrespondenceTemplate_Channel", "[Channel] IN ('E', 'L')");
                    table.CheckConstraint("CK_CorrespondenceTemplate_EmailBody", "[Channel] <> 'E' OR ([Subject] IS NOT NULL AND [Body] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_CorrespondenceTemplates_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CorrespondenceTemplates_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EmailServerSettings",
                columns: table => new
                {
                    EmailServerSettingId = table.Column<int>(type: "int", nullable: false),
                    SmtpHost = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    SmtpPort = table.Column<int>(type: "int", nullable: false),
                    UseTls = table.Column<bool>(type: "bit", nullable: false),
                    Username = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    PasswordSecretName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    PasswordEncrypted = table.Column<byte[]>(type: "varbinary(256)", maxLength: 256, nullable: true),
                    FromAddress = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    FromDisplayName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReplyToAddress = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailServerSettings", x => x.EmailServerSettingId);
                    table.CheckConstraint("CK_EmailServerSetting_SingleRow", "[EmailServerSettingId] = 1");
                    table.ForeignKey(
                        name: "FK_EmailServerSettings_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EmailServerSettings_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Lenders",
                columns: table => new
                {
                    LenderId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LenderCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    LenderName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CountryCode = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: false),
                    AddressLine1 = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AddressLine2 = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AddressLine3 = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    City = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    StateProvince = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    PostalCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    StaffContactPhone = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    BorrowerCallCenterPhone = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    AchRoutingNumber = table.Column<string>(type: "char(9)", unicode: false, fixedLength: true, maxLength: 9, nullable: true),
                    AchAccountNumber = table.Column<byte[]>(type: "varbinary(256)", maxLength: 256, nullable: true),
                    AchRateDiscount = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    Metro2EquifaxProgramId = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: true),
                    Metro2ExperianProgramId = table.Column<string>(type: "varchar(5)", unicode: false, maxLength: 5, nullable: true),
                    Metro2TransUnionProgramId = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: true),
                    Metro2InnovisProgramId = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: true),
                    Metro2ReporterName = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Metro2ReporterAddress = table.Column<string>(type: "nvarchar(96)", maxLength: 96, nullable: true),
                    Metro2ReporterPhone = table.Column<string>(type: "char(10)", unicode: false, fixedLength: true, maxLength: 10, nullable: true),
                    Metro2IdentificationNumber = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    Metro2ProgramDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Metro2ProgramRevisionDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Lenders", x => x.LenderId);
                    table.CheckConstraint("CK_Lender_AchRateDiscount", "[AchRateDiscount] >= 0");
                    table.ForeignKey(
                        name: "FK_Lenders_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Lenders_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "People",
                columns: table => new
                {
                    PersonId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccountNumber = table.Column<string>(type: "char(10)", unicode: false, fixedLength: true, maxLength: 10, nullable: false),
                    FirstName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    MiddleInitial = table.Column<string>(type: "nchar(1)", fixedLength: true, maxLength: 1, nullable: true),
                    LastName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    GenerationCode = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: true),
                    DateOfBirth = table.Column<DateOnly>(type: "date", nullable: true),
                    Ssn = table.Column<byte[]>(type: "varbinary(256)", maxLength: 256, nullable: true),
                    SsnHmac = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: true),
                    SsnLast4 = table.Column<string>(type: "char(4)", unicode: false, fixedLength: true, maxLength: 4, nullable: true),
                    DriverLicenseNumber = table.Column<byte[]>(type: "varbinary(256)", maxLength: 256, nullable: true),
                    DriverLicenseState = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_People", x => x.PersonId);
                    table.CheckConstraint("CK_Person_AccountNumber", "LEN([AccountNumber]) = 10 AND [AccountNumber] NOT LIKE '%[^0-9]%'");
                    table.ForeignKey(
                        name: "FK_People_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_People_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PermissionTemplates",
                columns: table => new
                {
                    PermissionTemplateId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PermissionTemplates", x => x.PermissionTemplateId);
                    table.ForeignKey(
                        name: "FK_PermissionTemplates_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PermissionTemplates_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UserFieldPermissions",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "int", nullable: false),
                    EntityName = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                    FieldName = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                    Access = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserFieldPermissions", x => new { x.UserId, x.EntityName, x.FieldName });
                    table.CheckConstraint("CK_UserFieldPermission_Access", "[Access] IN ('N', 'I', 'U')");
                    table.ForeignKey(
                        name: "FK_UserFieldPermissions_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UserFieldPermissions_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UserFieldPermissions_AppUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VariableRateSchedules",
                columns: table => new
                {
                    VariableRateScheduleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Label = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VariableRateSchedules", x => x.VariableRateScheduleId);
                    table.ForeignKey(
                        name: "FK_VariableRateSchedules_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VariableRateSchedules_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanPrograms",
                columns: table => new
                {
                    LoanTypeCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    LoanProgramName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    LenderId = table.Column<int>(type: "int", nullable: false),
                    MinimumPaymentAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    MaximumRepaymentTermMonths = table.Column<int>(type: "int", nullable: false),
                    RateType = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    ZeroRateAllowed = table.Column<bool>(type: "bit", nullable: false),
                    DaysToFirstPayment = table.Column<int>(type: "int", nullable: false),
                    LateFeeType = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    LateFeeValue = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                    LateFeeMinimum = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: true),
                    LateFeeMaximum = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: true),
                    OnTimePaymentPercent = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    ReportToCreditBureaus = table.Column<bool>(type: "bit", nullable: false),
                    Metro2PortfolioType = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: true),
                    Metro2AccountType = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanPrograms", x => x.LoanTypeCode);
                    table.UniqueConstraint("AK_LoanPrograms_LoanTypeCode_LenderId", x => new { x.LoanTypeCode, x.LenderId });
                    table.CheckConstraint("CK_LoanProgram_DaysToFirstPayment", "[DaysToFirstPayment] >= 0");
                    table.CheckConstraint("CK_LoanProgram_LateFeeRange", "[LateFeeMinimum] IS NULL OR [LateFeeMaximum] IS NULL OR [LateFeeMaximum] >= [LateFeeMinimum]");
                    table.CheckConstraint("CK_LoanProgram_LateFeeType", "[LateFeeType] IN ('F', 'P', 'N')");
                    table.CheckConstraint("CK_LoanProgram_MaximumRepaymentTermMonths", "[MaximumRepaymentTermMonths] > 0");
                    table.CheckConstraint("CK_LoanProgram_Metro2Fields", "[ReportToCreditBureaus] = 0 OR ([Metro2PortfolioType] IS NOT NULL AND [Metro2AccountType] IS NOT NULL)");
                    table.CheckConstraint("CK_LoanProgram_OnTimePaymentPercent", "[OnTimePaymentPercent] > 0 AND [OnTimePaymentPercent] <= 100");
                    table.CheckConstraint("CK_LoanProgram_RateType", "[RateType] IN ('F', 'V')");
                    table.ForeignKey(
                        name: "FK_LoanPrograms_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanPrograms_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanPrograms_Lenders_LenderId",
                        column: x => x.LenderId,
                        principalTable: "Lenders",
                        principalColumn: "LenderId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Metro2Files",
                columns: table => new
                {
                    Metro2FileId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LenderId = table.Column<int>(type: "int", nullable: false),
                    ReportingMonth = table.Column<DateOnly>(type: "date", nullable: false),
                    CycleNumber = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: false),
                    RecordCount = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Metro2Files", x => x.Metro2FileId);
                    table.CheckConstraint("CK_Metro2File_Status", "[Status] IN ('BUILT', 'SENT', 'ACCEPTED', 'REJECTED')");
                    table.ForeignKey(
                        name: "FK_Metro2Files_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Metro2Files_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Metro2Files_Lenders_LenderId",
                        column: x => x.LenderId,
                        principalTable: "Lenders",
                        principalColumn: "LenderId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PersonAddresses",
                columns: table => new
                {
                    PersonAddressId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PersonId = table.Column<int>(type: "int", nullable: false),
                    AddressType = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    CountryCode = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: false),
                    AddressLine1 = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    AddressLine2 = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AddressLine3 = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    City = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    StateProvince = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    PostalCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ReturnedMailCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false, defaultValue: "NONE"),
                    ReturnedMailDate = table.Column<DateOnly>(type: "date", nullable: true),
                    IsPrimary = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PersonAddresses", x => x.PersonAddressId);
                    table.CheckConstraint("CK_PersonAddress_AddressType", "[AddressType] IN ('MAILING', 'PERMANENT', 'OTHER')");
                    table.CheckConstraint("CK_PersonAddress_ReturnedMailCode", "[ReturnedMailCode] IN ('NONE', 'RETURNED', 'BAD')");
                    table.ForeignKey(
                        name: "FK_PersonAddresses_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PersonAddresses_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PersonAddresses_People_PersonId",
                        column: x => x.PersonId,
                        principalTable: "People",
                        principalColumn: "PersonId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PersonPhones",
                columns: table => new
                {
                    PersonPhoneId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PersonId = table.Column<int>(type: "int", nullable: false),
                    PhoneNumber = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    PhoneType = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    IsPrimary = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PersonPhones", x => x.PersonPhoneId);
                    table.CheckConstraint("CK_PersonPhone_PhoneType", "[PhoneType] IN ('M', 'H', 'W')");
                    table.ForeignKey(
                        name: "FK_PersonPhones_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PersonPhones_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PersonPhones_People_PersonId",
                        column: x => x.PersonId,
                        principalTable: "People",
                        principalColumn: "PersonId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PermissionTemplateFields",
                columns: table => new
                {
                    PermissionTemplateId = table.Column<int>(type: "int", nullable: false),
                    EntityName = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                    FieldName = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                    Access = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PermissionTemplateFields", x => new { x.PermissionTemplateId, x.EntityName, x.FieldName });
                    table.CheckConstraint("CK_PermissionTemplateField_Access", "[Access] IN ('N', 'I', 'U')");
                    table.ForeignKey(
                        name: "FK_PermissionTemplateFields_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PermissionTemplateFields_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PermissionTemplateFields_PermissionTemplates_PermissionTemplateId",
                        column: x => x.PermissionTemplateId,
                        principalTable: "PermissionTemplates",
                        principalColumn: "PermissionTemplateId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VariableRateEntries",
                columns: table => new
                {
                    VariableRateEntryId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    VariableRateScheduleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Rate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VariableRateEntries", x => x.VariableRateEntryId);
                    table.CheckConstraint("CK_VariableRateEntry_Dates", "[EndDate] IS NULL OR [EndDate] >= [StartDate]");
                    table.CheckConstraint("CK_VariableRateEntry_Rate", "[Rate] >= 0");
                    table.ForeignKey(
                        name: "FK_VariableRateEntries_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VariableRateEntries_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VariableRateEntries_VariableRateSchedules_VariableRateScheduleId",
                        column: x => x.VariableRateScheduleId,
                        principalTable: "VariableRateSchedules",
                        principalColumn: "VariableRateScheduleId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanProgramDelinquencySteps",
                columns: table => new
                {
                    DelinquencyStepId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanTypeCode = table.Column<string>(type: "varchar(10)", nullable: false),
                    DaysLate = table.Column<int>(type: "int", nullable: false),
                    ActionCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    TemplateCode = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanProgramDelinquencySteps", x => x.DelinquencyStepId);
                    table.CheckConstraint("CK_LoanProgramDelinquencyStep_ActionCode", "[ActionCode] IN ('EMAIL', 'CALL', 'LETTER', 'LATEFEE')");
                    table.CheckConstraint("CK_LoanProgramDelinquencyStep_DaysLate", "[DaysLate] > 0");
                    table.ForeignKey(
                        name: "FK_LoanProgramDelinquencySteps_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanProgramDelinquencySteps_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanProgramDelinquencySteps_CorrespondenceTemplates_TemplateCode",
                        column: x => x.TemplateCode,
                        principalTable: "CorrespondenceTemplates",
                        principalColumn: "TemplateCode",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanProgramDelinquencySteps_LoanPrograms_LoanTypeCode",
                        column: x => x.LoanTypeCode,
                        principalTable: "LoanPrograms",
                        principalColumn: "LoanTypeCode",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GeneratedLetters",
                columns: table => new
                {
                    GeneratedLetterId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    PersonId = table.Column<int>(type: "int", nullable: false),
                    TemplateCode = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    TemplateVersion = table.Column<int>(type: "int", nullable: false),
                    LoanDelinquencyActionId = table.Column<int>(type: "int", nullable: true),
                    PersonAddressId = table.Column<int>(type: "int", nullable: false),
                    GeneratedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PdfContent = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    PrintStatus = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GeneratedLetters", x => x.GeneratedLetterId);
                    table.CheckConstraint("CK_GeneratedLetter_PrintStatus", "[PrintStatus] IN ('READY', 'PRINTED', 'MAILED')");
                    table.ForeignKey(
                        name: "FK_GeneratedLetters_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GeneratedLetters_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GeneratedLetters_CorrespondenceTemplates_TemplateCode",
                        column: x => x.TemplateCode,
                        principalTable: "CorrespondenceTemplates",
                        principalColumn: "TemplateCode",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GeneratedLetters_People_PersonId",
                        column: x => x.PersonId,
                        principalTable: "People",
                        principalColumn: "PersonId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GeneratedLetters_PersonAddresses_PersonAddressId",
                        column: x => x.PersonAddressId,
                        principalTable: "PersonAddresses",
                        principalColumn: "PersonAddressId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanCreditReportHistory",
                columns: table => new
                {
                    LoanCreditReportHistoryId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    ReportingMonth = table.Column<DateOnly>(type: "date", nullable: false),
                    DateOfAccountInformation = table.Column<DateOnly>(type: "date", nullable: false),
                    AccountStatusCode = table.Column<string>(type: "char(2)", unicode: false, fixedLength: true, maxLength: 2, nullable: false),
                    PaymentRating = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: true),
                    PaymentHistoryProfile = table.Column<string>(type: "char(24)", unicode: false, fixedLength: true, maxLength: 24, nullable: false),
                    CurrentBalance = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    AmountPastDue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    ScheduledMonthlyPayment = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    ActualPaymentAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    DateOfFirstDelinquency = table.Column<DateOnly>(type: "date", nullable: true),
                    DateOfLastPayment = table.Column<DateOnly>(type: "date", nullable: true),
                    SpecialCommentCode = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: true),
                    ComplianceConditionCode = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: true),
                    ConsumerInformationIndicator = table.Column<string>(type: "varchar(2)", unicode: false, maxLength: 2, nullable: true),
                    Metro2FileId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanCreditReportHistory", x => x.LoanCreditReportHistoryId);
                    table.CheckConstraint("CK_LoanCreditReportHistory_ReportingMonth", "DAY([ReportingMonth]) = 1");
                    table.ForeignKey(
                        name: "FK_LoanCreditReportHistory_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanCreditReportHistory_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanCreditReportHistory_Metro2Files_Metro2FileId",
                        column: x => x.Metro2FileId,
                        principalTable: "Metro2Files",
                        principalColumn: "Metro2FileId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanDelinquencyActions",
                columns: table => new
                {
                    LoanDelinquencyActionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    DelinquencyStepId = table.Column<int>(type: "int", nullable: false),
                    ActionCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    DelinquencyDueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DaysLateWhenTriggered = table.Column<int>(type: "int", nullable: false),
                    TriggeredDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    CompletedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    CompletedByUserId = table.Column<int>(type: "int", nullable: true),
                    Outcome = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    LateFeeAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanDelinquencyActions", x => x.LoanDelinquencyActionId);
                    table.CheckConstraint("CK_LoanDelinquencyAction_ActionCode", "[ActionCode] IN ('EMAIL', 'CALL', 'LETTER', 'LATEFEE')");
                    table.CheckConstraint("CK_LoanDelinquencyAction_Status", "[Status] IN ('PENDING', 'DONE', 'FAILED', 'CANCELLED')");
                    table.ForeignKey(
                        name: "FK_LoanDelinquencyActions_AppUsers_CompletedByUserId",
                        column: x => x.CompletedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDelinquencyActions_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDelinquencyActions_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanDelinquencyActions_LoanProgramDelinquencySteps_DelinquencyStepId",
                        column: x => x.DelinquencyStepId,
                        principalTable: "LoanProgramDelinquencySteps",
                        principalColumn: "DelinquencyStepId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoanParties",
                columns: table => new
                {
                    LoanPartyId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    PersonId = table.Column<int>(type: "int", nullable: false),
                    Role = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    Sequence = table.Column<byte>(type: "tinyint", nullable: false),
                    Metro2EcoaCode = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanParties", x => x.LoanPartyId);
                    table.CheckConstraint("CK_LoanParty_Role", "[Role] IN ('B', 'C', 'R')");
                    table.CheckConstraint("CK_LoanParty_Sequence", "([Role] IN ('B','C') AND [Sequence] = 1) OR ([Role] = 'R' AND [Sequence] BETWEEN 1 AND 3)");
                    table.ForeignKey(
                        name: "FK_LoanParties_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanParties_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanParties_People_PersonId",
                        column: x => x.PersonId,
                        principalTable: "People",
                        principalColumn: "PersonId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Loans",
                columns: table => new
                {
                    LoanId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanNumber = table.Column<string>(type: "char(8)", unicode: false, fixedLength: true, maxLength: 8, nullable: false),
                    SourceLoanId = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                    LenderId = table.Column<int>(type: "int", nullable: false),
                    LoanTypeCode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    LoanStatus = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                    LoanStatusDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OriginalPrincipalAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    LoanOpenDate = table.Column<DateOnly>(type: "date", nullable: false),
                    LoanClosedDate = table.Column<DateOnly>(type: "date", nullable: true),
                    PrincipalBalance = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    InterestStartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    RateType = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    CurrentInterestRate = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                    VariableRateScheduleId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    InterestAccrued = table.Column<decimal>(type: "decimal(19,6)", precision: 19, scale: 6, nullable: false),
                    InterestPaid = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    LastAccrualDate = table.Column<DateOnly>(type: "date", nullable: true),
                    DateLastPaid = table.Column<DateOnly>(type: "date", nullable: true),
                    LateFeeAssessed = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    LateFeePaid = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    NextPaymentDueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PaymentDueDay = table.Column<byte>(type: "tinyint", nullable: false),
                    PartialPaymentAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    DaysPastDue = table.Column<int>(type: "int", nullable: false),
                    AmountPastDue = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    DateOfFirstDelinquency = table.Column<DateOnly>(type: "date", nullable: true),
                    CurrentPaymentTermId = table.Column<int>(type: "int", nullable: true),
                    PaymentMethod = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    AchRoutingNumber = table.Column<string>(type: "char(9)", unicode: false, fixedLength: true, maxLength: 9, nullable: true),
                    AchAccountNumber = table.Column<byte[]>(type: "varbinary(256)", maxLength: 256, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Loans", x => x.LoanId);
                    table.CheckConstraint("CK_Loan_AchDetails", "[PaymentMethod] <> 'A' OR ([AchRoutingNumber] IS NOT NULL AND [AchAccountNumber] IS NOT NULL)");
                    table.CheckConstraint("CK_Loan_LoanNumber", "LEN([LoanNumber]) = 8 AND [LoanNumber] NOT LIKE '%[^0-9]%'");
                    table.CheckConstraint("CK_Loan_LoanStatus", "[LoanStatus] IN ('ACTIVE', 'PAIDOFF', 'CLOSED')");
                    table.CheckConstraint("CK_Loan_PaymentDueDay", "[PaymentDueDay] BETWEEN 1 AND 28");
                    table.CheckConstraint("CK_Loan_PaymentMethod", "[PaymentMethod] IN ('A', 'P')");
                    table.CheckConstraint("CK_Loan_RateType", "[RateType] IN ('F', 'V')");
                    table.CheckConstraint("CK_Loan_VariableRateSchedule", "[RateType] <> 'V' OR [VariableRateScheduleId] IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_Loans_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Loans_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Loans_Lenders_LenderId",
                        column: x => x.LenderId,
                        principalTable: "Lenders",
                        principalColumn: "LenderId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Loans_LoanPrograms_LoanTypeCode_LenderId",
                        columns: x => new { x.LoanTypeCode, x.LenderId },
                        principalTable: "LoanPrograms",
                        principalColumns: new[] { "LoanTypeCode", "LenderId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Loans_VariableRateSchedules_VariableRateScheduleId",
                        column: x => x.VariableRateScheduleId,
                        principalTable: "VariableRateSchedules",
                        principalColumn: "VariableRateScheduleId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Payments",
                columns: table => new
                {
                    PaymentId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    InterestAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    LateFeeAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    PrincipalAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    TotalAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false, computedColumnSql: "[InterestAmount] + [LateFeeAmount] + [PrincipalAmount]", stored: true),
                    EffectiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ProcessedDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PaymentSource = table.Column<string>(type: "char(1)", unicode: false, fixedLength: true, maxLength: 1, nullable: false),
                    IsReversed = table.Column<bool>(type: "bit", nullable: false),
                    MonthsAdvanced = table.Column<int>(type: "int", nullable: false),
                    DueDateBefore = table.Column<DateOnly>(type: "date", nullable: false),
                    DueDateAfter = table.Column<DateOnly>(type: "date", nullable: false),
                    PartialBefore = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    PartialAfter = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payments", x => x.PaymentId);
                    table.CheckConstraint("CK_Payment_MonthsAdvanced", "[MonthsAdvanced] >= 0");
                    table.CheckConstraint("CK_Payment_PaymentSource", "[PaymentSource] IN ('A', 'C', 'O')");
                    table.ForeignKey(
                        name: "FK_Payments_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Payments_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Payments_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PaymentTerms",
                columns: table => new
                {
                    PaymentTermId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    ExpectedPaymentAmount = table.Column<decimal>(type: "decimal(19,2)", precision: 19, scale: 2, nullable: false),
                    NumberOfPayments = table.Column<int>(type: "int", nullable: false),
                    EffectiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                    FirstPaymentDueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentTerms", x => x.PaymentTermId);
                    table.CheckConstraint("CK_PaymentTerm_ExpectedPaymentAmount", "[ExpectedPaymentAmount] > 0");
                    table.CheckConstraint("CK_PaymentTerm_NumberOfPayments", "[NumberOfPayments] > 0");
                    table.ForeignKey(
                        name: "FK_PaymentTerms_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentTerms_AppUsers_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentTerms_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "LoanId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "AppUsers",
                columns: new[] { "UserId", "AdLogin", "AdObjectId", "CreatedAtUtc", "CreatedByUserId", "DisplayName", "IsActive", "IsAdmin", "UpdatedAtUtc", "UpdatedByUserId" },
                values: new object[] { 1, "SYSTEM", null, new DateTime(2026, 10, 30, 0, 0, 0, 0, DateTimeKind.Utc), 1, "System (jobs and loan loads)", true, false, new DateTime(2026, 10, 30, 0, 0, 0, 0, DateTimeKind.Utc), 1 });

            migrationBuilder.CreateIndex(
                name: "IX_AppUsers_AdLogin",
                table: "AppUsers",
                column: "AdLogin",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppUsers_AdObjectId",
                table: "AppUsers",
                column: "AdObjectId",
                unique: true,
                filter: "[AdObjectId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AppUsers_CreatedByUserId",
                table: "AppUsers",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AppUsers_UpdatedByUserId",
                table: "AppUsers",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_OccurredAtUtc",
                table: "AuditLog",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_TableName_RecordKey",
                table: "AuditLog",
                columns: new[] { "TableName", "RecordKey" });

            migrationBuilder.CreateIndex(
                name: "IX_CorrespondenceTemplates_CreatedByUserId",
                table: "CorrespondenceTemplates",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CorrespondenceTemplates_UpdatedByUserId",
                table: "CorrespondenceTemplates",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_EmailServerSettings_CreatedByUserId",
                table: "EmailServerSettings",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_EmailServerSettings_UpdatedByUserId",
                table: "EmailServerSettings",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedLetters_CreatedByUserId",
                table: "GeneratedLetters",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedLetters_LoanDelinquencyActionId",
                table: "GeneratedLetters",
                column: "LoanDelinquencyActionId");

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedLetters_LoanId",
                table: "GeneratedLetters",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedLetters_PersonAddressId",
                table: "GeneratedLetters",
                column: "PersonAddressId");

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedLetters_PersonId",
                table: "GeneratedLetters",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedLetters_PrintStatus",
                table: "GeneratedLetters",
                column: "PrintStatus");

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedLetters_TemplateCode",
                table: "GeneratedLetters",
                column: "TemplateCode");

            migrationBuilder.CreateIndex(
                name: "IX_GeneratedLetters_UpdatedByUserId",
                table: "GeneratedLetters",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Lenders_CreatedByUserId",
                table: "Lenders",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Lenders_LenderCode",
                table: "Lenders",
                column: "LenderCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Lenders_UpdatedByUserId",
                table: "Lenders",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanCreditReportHistory_CreatedByUserId",
                table: "LoanCreditReportHistory",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanCreditReportHistory_LoanId_ReportingMonth",
                table: "LoanCreditReportHistory",
                columns: new[] { "LoanId", "ReportingMonth" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoanCreditReportHistory_Metro2FileId",
                table: "LoanCreditReportHistory",
                column: "Metro2FileId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanCreditReportHistory_UpdatedByUserId",
                table: "LoanCreditReportHistory",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyActions_CompletedByUserId",
                table: "LoanDelinquencyActions",
                column: "CompletedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyActions_CreatedByUserId",
                table: "LoanDelinquencyActions",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyActions_DelinquencyStepId",
                table: "LoanDelinquencyActions",
                column: "DelinquencyStepId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyActions_LoanId_DelinquencyStepId_DelinquencyDueDate",
                table: "LoanDelinquencyActions",
                columns: new[] { "LoanId", "DelinquencyStepId", "DelinquencyDueDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyActions_Status_ActionCode",
                table: "LoanDelinquencyActions",
                columns: new[] { "Status", "ActionCode" });

            migrationBuilder.CreateIndex(
                name: "IX_LoanDelinquencyActions_UpdatedByUserId",
                table: "LoanDelinquencyActions",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanParties_CreatedByUserId",
                table: "LoanParties",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanParties_LoanId_PersonId",
                table: "LoanParties",
                columns: new[] { "LoanId", "PersonId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoanParties_LoanId_Role_Sequence",
                table: "LoanParties",
                columns: new[] { "LoanId", "Role", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoanParties_PersonId",
                table: "LoanParties",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanParties_UpdatedByUserId",
                table: "LoanParties",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanProgramDelinquencySteps_CreatedByUserId",
                table: "LoanProgramDelinquencySteps",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanProgramDelinquencySteps_LoanTypeCode_DaysLate_ActionCode",
                table: "LoanProgramDelinquencySteps",
                columns: new[] { "LoanTypeCode", "DaysLate", "ActionCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoanProgramDelinquencySteps_TemplateCode",
                table: "LoanProgramDelinquencySteps",
                column: "TemplateCode");

            migrationBuilder.CreateIndex(
                name: "IX_LoanProgramDelinquencySteps_UpdatedByUserId",
                table: "LoanProgramDelinquencySteps",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanPrograms_CreatedByUserId",
                table: "LoanPrograms",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanPrograms_LenderId",
                table: "LoanPrograms",
                column: "LenderId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanPrograms_UpdatedByUserId",
                table: "LoanPrograms",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_CreatedByUserId",
                table: "Loans",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_CurrentPaymentTermId",
                table: "Loans",
                column: "CurrentPaymentTermId");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_LenderId",
                table: "Loans",
                column: "LenderId");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_LoanNumber",
                table: "Loans",
                column: "LoanNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Loans_LoanStatus_NextPaymentDueDate",
                table: "Loans",
                columns: new[] { "LoanStatus", "NextPaymentDueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Loans_LoanTypeCode_LenderId",
                table: "Loans",
                columns: new[] { "LoanTypeCode", "LenderId" });

            migrationBuilder.CreateIndex(
                name: "IX_Loans_SourceLoanId",
                table: "Loans",
                column: "SourceLoanId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Loans_UpdatedByUserId",
                table: "Loans",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_VariableRateScheduleId",
                table: "Loans",
                column: "VariableRateScheduleId");

            migrationBuilder.CreateIndex(
                name: "IX_Metro2Files_CreatedByUserId",
                table: "Metro2Files",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Metro2Files_LenderId_ReportingMonth",
                table: "Metro2Files",
                columns: new[] { "LenderId", "ReportingMonth" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Metro2Files_UpdatedByUserId",
                table: "Metro2Files",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_CreatedByUserId",
                table: "Payments",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_LoanId_EffectiveDate",
                table: "Payments",
                columns: new[] { "LoanId", "EffectiveDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_UpdatedByUserId",
                table: "Payments",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTerms_CreatedByUserId",
                table: "PaymentTerms",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTerms_LoanId",
                table: "PaymentTerms",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTerms_UpdatedByUserId",
                table: "PaymentTerms",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_People_AccountNumber",
                table: "People",
                column: "AccountNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_People_CreatedByUserId",
                table: "People",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_People_LastName_FirstName",
                table: "People",
                columns: new[] { "LastName", "FirstName" });

            migrationBuilder.CreateIndex(
                name: "IX_People_SsnHmac",
                table: "People",
                column: "SsnHmac",
                unique: true,
                filter: "[SsnHmac] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_People_SsnLast4",
                table: "People",
                column: "SsnLast4");

            migrationBuilder.CreateIndex(
                name: "IX_People_UpdatedByUserId",
                table: "People",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PermissionTemplateFields_CreatedByUserId",
                table: "PermissionTemplateFields",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PermissionTemplateFields_UpdatedByUserId",
                table: "PermissionTemplateFields",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PermissionTemplates_CreatedByUserId",
                table: "PermissionTemplates",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PermissionTemplates_Name",
                table: "PermissionTemplates",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PermissionTemplates_UpdatedByUserId",
                table: "PermissionTemplates",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAddresses_CreatedByUserId",
                table: "PersonAddresses",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAddresses_UpdatedByUserId",
                table: "PersonAddresses",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "UX_PersonAddress_OnePrimary",
                table: "PersonAddresses",
                column: "PersonId",
                unique: true,
                filter: "[IsPrimary] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_PersonPhones_CreatedByUserId",
                table: "PersonPhones",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonPhones_UpdatedByUserId",
                table: "PersonPhones",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "UX_PersonPhone_OnePrimary",
                table: "PersonPhones",
                column: "PersonId",
                unique: true,
                filter: "[IsPrimary] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_UserFieldPermissions_CreatedByUserId",
                table: "UserFieldPermissions",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_UserFieldPermissions_UpdatedByUserId",
                table: "UserFieldPermissions",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VariableRateEntries_CreatedByUserId",
                table: "VariableRateEntries",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VariableRateEntries_UpdatedByUserId",
                table: "VariableRateEntries",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VariableRateEntries_VariableRateScheduleId_StartDate",
                table: "VariableRateEntries",
                columns: new[] { "VariableRateScheduleId", "StartDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VariableRateSchedules_CreatedByUserId",
                table: "VariableRateSchedules",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VariableRateSchedules_Label",
                table: "VariableRateSchedules",
                column: "Label",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VariableRateSchedules_UpdatedByUserId",
                table: "VariableRateSchedules",
                column: "UpdatedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_GeneratedLetters_LoanDelinquencyActions_LoanDelinquencyActionId",
                table: "GeneratedLetters",
                column: "LoanDelinquencyActionId",
                principalTable: "LoanDelinquencyActions",
                principalColumn: "LoanDelinquencyActionId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_GeneratedLetters_Loans_LoanId",
                table: "GeneratedLetters",
                column: "LoanId",
                principalTable: "Loans",
                principalColumn: "LoanId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoanCreditReportHistory_Loans_LoanId",
                table: "LoanCreditReportHistory",
                column: "LoanId",
                principalTable: "Loans",
                principalColumn: "LoanId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoanDelinquencyActions_Loans_LoanId",
                table: "LoanDelinquencyActions",
                column: "LoanId",
                principalTable: "Loans",
                principalColumn: "LoanId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoanParties_Loans_LoanId",
                table: "LoanParties",
                column: "LoanId",
                principalTable: "Loans",
                principalColumn: "LoanId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Loans_PaymentTerms_CurrentPaymentTermId",
                table: "Loans",
                column: "CurrentPaymentTermId",
                principalTable: "PaymentTerms",
                principalColumn: "PaymentTermId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Lenders_AppUsers_CreatedByUserId",
                table: "Lenders");

            migrationBuilder.DropForeignKey(
                name: "FK_Lenders_AppUsers_UpdatedByUserId",
                table: "Lenders");

            migrationBuilder.DropForeignKey(
                name: "FK_LoanPrograms_AppUsers_CreatedByUserId",
                table: "LoanPrograms");

            migrationBuilder.DropForeignKey(
                name: "FK_LoanPrograms_AppUsers_UpdatedByUserId",
                table: "LoanPrograms");

            migrationBuilder.DropForeignKey(
                name: "FK_Loans_AppUsers_CreatedByUserId",
                table: "Loans");

            migrationBuilder.DropForeignKey(
                name: "FK_Loans_AppUsers_UpdatedByUserId",
                table: "Loans");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentTerms_AppUsers_CreatedByUserId",
                table: "PaymentTerms");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentTerms_AppUsers_UpdatedByUserId",
                table: "PaymentTerms");

            migrationBuilder.DropForeignKey(
                name: "FK_VariableRateSchedules_AppUsers_CreatedByUserId",
                table: "VariableRateSchedules");

            migrationBuilder.DropForeignKey(
                name: "FK_VariableRateSchedules_AppUsers_UpdatedByUserId",
                table: "VariableRateSchedules");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentTerms_Loans_LoanId",
                table: "PaymentTerms");

            migrationBuilder.DropTable(
                name: "AuditLog");

            migrationBuilder.DropTable(
                name: "EmailServerSettings");

            migrationBuilder.DropTable(
                name: "GeneratedLetters");

            migrationBuilder.DropTable(
                name: "LoanCreditReportHistory");

            migrationBuilder.DropTable(
                name: "LoanParties");

            migrationBuilder.DropTable(
                name: "Payments");

            migrationBuilder.DropTable(
                name: "PermissionTemplateFields");

            migrationBuilder.DropTable(
                name: "PersonPhones");

            migrationBuilder.DropTable(
                name: "UserFieldPermissions");

            migrationBuilder.DropTable(
                name: "VariableRateEntries");

            migrationBuilder.DropTable(
                name: "LoanDelinquencyActions");

            migrationBuilder.DropTable(
                name: "PersonAddresses");

            migrationBuilder.DropTable(
                name: "Metro2Files");

            migrationBuilder.DropTable(
                name: "PermissionTemplates");

            migrationBuilder.DropTable(
                name: "LoanProgramDelinquencySteps");

            migrationBuilder.DropTable(
                name: "People");

            migrationBuilder.DropTable(
                name: "CorrespondenceTemplates");

            migrationBuilder.DropTable(
                name: "AppUsers");

            migrationBuilder.DropTable(
                name: "Loans");

            migrationBuilder.DropTable(
                name: "LoanPrograms");

            migrationBuilder.DropTable(
                name: "PaymentTerms");

            migrationBuilder.DropTable(
                name: "VariableRateSchedules");

            migrationBuilder.DropTable(
                name: "Lenders");

            migrationBuilder.DropSequence(
                name: "LoanNumberSeq");

            migrationBuilder.DropSequence(
                name: "PersonAccountNumberSeq");
        }
    }
}
