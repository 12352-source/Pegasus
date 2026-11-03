namespace Sls.Domain;

/// <summary>A labelled variable-rate table. Variable-rate loans store its GUID.</summary>
public class VariableRateSchedule : AuditableEntity
{
    public Guid VariableRateScheduleId { get; set; }
    public string Label { get; set; } = "";

    public List<VariableRateEntry> Entries { get; set; } = [];
}

public class VariableRateEntry : AuditableEntity
{
    public int VariableRateEntryId { get; set; }
    public Guid VariableRateScheduleId { get; set; }
    public VariableRateSchedule Schedule { get; set; } = null!;

    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }            // null = open-ended
    public decimal Rate { get; set; }                 // annual, percent
}
