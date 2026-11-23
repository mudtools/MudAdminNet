namespace MudAdmin.Api.Contracts.Querying;

/// <summary>排序项（中性描述，不绑定 ORM）</summary>
public sealed record OrderByItem(string Column, bool Ascending);
