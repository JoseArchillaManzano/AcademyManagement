namespace Academy.Web.Components.Layout;

public sealed record RecordsTableState(string Query, int Page, int PageSize, int? SortColumn, bool Descending);
