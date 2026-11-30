using System.Data;
using Dapper;

namespace Viento.DataAccess.Execution;

/// <summary>
/// Builds table-valued parameters for the stored procedures. Columns must be added in the exact order of the SQL type
/// (e.g. [catalog].[VariantTvp]); SQL Server maps TVP columns by position, not by name.
/// </summary>
internal static class Tvp
{
    public static SqlMapper.ICustomQueryParameter Create(string typeName, Action<DataTable> defineColumns, IEnumerable<object?[]> rows)
    {
        var table = new DataTable();
        defineColumns(table);
        foreach (var row in rows) table.Rows.Add(row.Select(v => v ?? DBNull.Value).ToArray());
        return table.AsTableValuedParameter(typeName);
    }

    /// <summary>[catalog].[IdListTvp] (Id, Ordinal). Duplicate ids are dropped (the type has a primary key on Id).</summary>
    public static SqlMapper.ICustomQueryParameter IdList(IEnumerable<long> ids) =>
        Create("[catalog].[IdListTvp]", t =>
        {
            t.Columns.Add("Id", typeof(long));
            t.Columns.Add("Ordinal", typeof(int));
        }, ids.Distinct().Select((id, i) => new object?[] { id, i }));

    public static SqlMapper.ICustomQueryParameter IdList(IEnumerable<int> ids) => IdList(ids.Select(i => (long)i));

    /// <summary>[inventory].[StockQtyTvp] (VariantId, Qty). Quantities of the same variant are added together.</summary>
    public static SqlMapper.ICustomQueryParameter StockQty(IEnumerable<IRepositories.Commerce.VariantQty> items) =>
        Create("[inventory].[StockQtyTvp]", t =>
        {
            t.Columns.Add("VariantId", typeof(long));
            t.Columns.Add("Qty", typeof(int));
        }, items.GroupBy(i => i.VariantId).Select(g => new object?[] { g.Key, g.Sum(x => x.Qty) }));
}
