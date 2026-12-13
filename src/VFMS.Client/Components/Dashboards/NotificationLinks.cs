using VFMS.Contracts.Dashboards;

namespace VFMS.Client.Components.Dashboards;

/// <summary>Maps a notification's target entity to the page that shows it, per role. Null = no related page.</summary>
public static class NotificationLinks
{
    public static string? For(DashboardNotice n, Func<string, bool> inRole)
    {
        bool manager = inRole("Manager") || inRole("Admin"), staff = inRole("Staff"), trainer = inRole("PT") || inRole("YogaInstructor");
        if (n.EntityType == "PTPurchase" && n.TargetType == DashboardNoticeTargets.PTCheckout &&
            !string.IsNullOrWhiteSpace(n.PTOrderNumber))
            return $"/pt-checkout/{Uri.EscapeDataString(n.PTOrderNumber)}";

        if (n.ContractId is > 0 && n.EntityType is "PTSession" or "PTFreeze" or "PTPurchase")
        {
            if (n.TargetType == DashboardNoticeTargets.PTLearner)
                return $"/my-pt-packages?contract={n.ContractId}";
            if (n.TargetType == DashboardNoticeTargets.PTTrainer && inRole("PT"))
                return $"/pt/assigned-members/{n.ContractId}";
        }

        return n.EntityType switch
        {
            "MembershipFreeze" => manager ? "/manager/membership-freeze-requests" : "/my-freeze-requests",
            "PTFreeze" => manager ? "/manager/pt-freeze-requests" : "/my-pt-packages",
            "PTPurchase" => staff ? "/staff/pt-cash-receipt" : "/my-pt-packages",
            "PTSession" => manager ? "/manager/pt-attendance-disputes" : "/my-pt-packages",
            "Order" when n.TargetType == DashboardNoticeTargets.OrderReview && n.EntityId is > 0 => $"/my-transactions/{n.EntityId}",
            "PaymentTransaction" or "Order" => "/my-transactions",
            "GymAnnouncement" => "/announcements",
            "SupplementOrder" => manager ? "/manager/supplement-orders" : staff ? "/staff/supplement-orders" : "/my-supplement-orders",
            "PurchaseProposal" => manager ? "/manager/purchase-proposals" : "/staff/purchase-proposals",
            "EquipmentIssueReport" => manager ? "/manager/equipment-issues" : staff ? "/staff/equipment-issues" : "/equipment-issues",
            "Competition" or "CompetitionJoin" => "/competitions",
            "LockerRentalContract" => n.EntityId is { } id
                ? manager ? $"/manager/locker-contracts/{id}" : staff ? $"/staff/locker-contracts/{id}" : "/my-locker"
                : "/my-locker",
            "YogaClass" or "YogaClassSchedule" => manager ? "/manager/yoga" : staff ? "/yoga/schedule" :
                inRole("YogaInstructor") && n.TargetType != DashboardNoticeTargets.YogaLearner ? "/pt/yoga" : "/yoga/my-bookings",
            "YogaClassOpeningRequest" => manager ? "/manager/yoga" : "/pt/yoga/class-requests",
            "WorkoutPlan" => "/workout",
            "TrainerApplication" => manager ? "/manager/trainer-applications" : trainer ? "/pt/trainer-profile" : "/careers/trainer/status",
            "TrainerProfile" => "/pt/trainer-profile",
            "TrainerGymAccess" => "/profile",
            _ => null
        };
    }
}
