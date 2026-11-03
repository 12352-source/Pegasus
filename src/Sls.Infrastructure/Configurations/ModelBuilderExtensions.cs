using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Sls.Infrastructure.Configurations;

/// <summary>Shorthand for the column types in docs/02-data-model.md.</summary>
internal static class ModelBuilderExtensions
{
    /// <summary>varchar / char code or number column.</summary>
    public static PropertyBuilder<T> Code<T>(this PropertyBuilder<T> p, int length, bool fixedLength = false) =>
        p.HasMaxLength(length).IsUnicode(false).IsFixedLength(fixedLength);

    /// <summary>decimal(19,2)</summary>
    public static PropertyBuilder<T> Money<T>(this PropertyBuilder<T> p) => p.HasPrecision(19, 2);

    /// <summary>decimal(9,6) — rates and percentages</summary>
    public static PropertyBuilder<T> Rate<T>(this PropertyBuilder<T> p) => p.HasPrecision(9, 6);

    /// <summary>varbinary(256) — room for an encrypted SSN, license or bank account number.</summary>
    public static PropertyBuilder<T> Encrypted<T>(this PropertyBuilder<T> p) => p.HasMaxLength(256);

    public static EntityTypeBuilder<T> Check<T>(this EntityTypeBuilder<T> b, string name, string sql) where T : class =>
        b.ToTable(t => t.HasCheckConstraint($"CK_{typeof(T).Name}_{name}", sql));

    /// <summary>CHECK that a code column holds one of the allowed values (null allowed if nullable).</summary>
    public static EntityTypeBuilder<T> CheckIn<T>(this EntityTypeBuilder<T> b, string column, string[] values, bool nullable = false)
        where T : class
    {
        var list = string.Join(", ", values.Select(v => $"'{v}'"));
        var sql = nullable ? $"[{column}] IS NULL OR [{column}] IN ({list})" : $"[{column}] IN ({list})";
        return b.Check(column, sql);
    }

    public static string AllDigits(string column, int length) =>
        $"LEN([{column}]) = {length} AND [{column}] NOT LIKE '%[^0-9]%'";
}
