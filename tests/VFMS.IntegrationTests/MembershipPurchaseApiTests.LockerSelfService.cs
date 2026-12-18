using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace VFMS.IntegrationTests;

public sealed partial class MembershipPurchaseApiTests
{
    // Customer-side accounts (Customer, PT, YogaInstructor) may rent a locker themselves; desk roles may not.
    [Theory]
    [InlineData("member", "Member")]
    [InlineData("buyer", "PT")]
    public async Task CustomerSideAccountsCanRentAFreeLockerOnline(string username, string role)
    {
        var (lockerId, policyId) = await PrepareLocker();
        using var renter = Client(username, role);
        var checkout = await CreateOnlineLockerCheckout(renter, new { lockerId, policyId });
        Assert.Equal("Pending", checkout.GetProperty("status").GetString());
    }

    [Fact]
    public async Task DeskRolesCannotRentLockersOnline()
    {
        var (lockerId, policyId) = await PrepareLocker();
        using var staff = Client("staff", "Staff");
        using var response = await staff.PostAsJsonAsync("/api/lockers/rentals", new { lockerId, policyId });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
