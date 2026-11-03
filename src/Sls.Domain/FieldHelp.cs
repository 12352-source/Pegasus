namespace Sls.Domain;

/// <summary>
/// The text of a field's help bubble on the website (Q-67). Loaded by db/field-help.sql and never
/// edited by the app, so it has no standard columns and isn't audited.
/// </summary>
public class FieldHelp
{
    public const int MaxLength = 1000;

    public string EntityName { get; set; } = "";
    public string FieldName { get; set; } = "";
    public string HelpText { get; set; } = "";
}
