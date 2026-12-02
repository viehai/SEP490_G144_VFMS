using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace VFMS.IntegrationTests;

public sealed partial class MembershipPurchaseApiTests
{
    // A zone holds at most 20 lockers, both when it is created and when lockers are added one by one.
    [Fact]
    public async Task LockerZoneHoldsAtMostTwentyLockers()
    {
        await PrepareLocker();
        using var manager = Client("manager", "Manager");
        using var tooMany = await manager.PostAsJsonAsync("/api/lockers/manager/zones", new { floor = 1, lockerCount = 21 });
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        using var created = await manager.PostAsJsonAsync("/api/lockers/manager/zones", new { floor = 1, lockerCount = 20 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var zoneId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        using var full = await manager.PostAsJsonAsync("/api/lockers/manager/lockers", new { zoneId });
        Assert.Equal(HttpStatusCode.BadRequest, full.StatusCode);
    }
}
