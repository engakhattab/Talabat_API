using System.Text.Json;

namespace Talabat.Admin.API.Tests.Infrastructure;

/// <summary>Reads a page of orders as the lists return it.</summary>
public static class OrderPages
{
    /// <summary>The names of the listed orders' stages, in the page's order.</summary>
    public static IEnumerable<string> Names(this EveryStage stages, JsonElement page) =>
        page.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetInt32())
            .Select(id => stages.Orders.Single(order => order.Value.Id == id).Key)
            .ToList();

    public static (int Page, int PageSize, int TotalCount) Paging(this JsonElement page) =>
        (page.GetProperty("page").GetInt32(),
            page.GetProperty("pageSize").GetInt32(),
            page.GetProperty("totalCount").GetInt32());
}
