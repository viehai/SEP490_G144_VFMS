using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.IntegrationTests;

internal static class TestSeed
{
    public static Order PaidPTOrder(string memberUserId, int credits)
    {
        var package = new Package
        {
            Name = "PT plan",
            Price = 100,
            Components = [new PackageComponent { ComponentType = ComponentType.PT, SessionCount = credits }]
        };
        return new Order
        {
            OrderNumber = $"ORD-{Guid.NewGuid():N}",
            PurchaserUserId = memberUserId,
            OrderStatus = OrderStatus.Paid,
            Items = [new OrderItem
            {
                Package = package,
                BeneficiaryUserId = memberUserId,
                UnitPriceSnapshot = package.Price,
                PackageNameSnapshot = package.Name,
                ComponentTermsSnapshot = System.Text.Json.JsonSerializer.Serialize(new[]
                {
                    new { Type = ComponentType.PT, SessionCount = credits }
                })
            }]
        };
    }

    /// <summary>A paid one-component package and a membership for the member: Active from 5 days ago for 25 more days.</summary>
    public static MemberMembership Membership(string memberUserId, ComponentType type = ComponentType.GYM, string? yogaLevel = null)
    {
        var package = new Package { Name = $"{type} plan", Price = 100 };
        var component = new PackageComponent { Package = package, ComponentType = type, DurationMonths = 1, YogaDifficultyLevel = yogaLevel };
        var order = new Order { OrderNumber = $"ORD-{Guid.NewGuid():N}", PurchaserUserId = memberUserId, OrderStatus = OrderStatus.Paid };
        var item = new OrderItem
        {
            Order = order, Package = package, BeneficiaryUserId = memberUserId, UnitPriceSnapshot = 100, PackageNameSnapshot = package.Name
        };
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        return new MemberMembership
        {
            OrderItem = item, PackageComponent = component, MemberUserId = memberUserId, MembershipStatus = MembershipStatus.Active,
            StartDate = today.AddDays(-5), EndDate = today.AddDays(25)
        };
    }
}
