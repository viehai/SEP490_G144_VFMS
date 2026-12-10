using Microsoft.EntityFrameworkCore;
using VFMS.Application.Services;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;

namespace VFMS.Infrastructure.Repositories;

internal static class TrainerEmployment
{
    public static IQueryable<ApplicationUser> WithTrainerInfo(this IQueryable<ApplicationUser> users) =>
        users.Include(u => u.TrainerProfile).Include(u => u.UserRoles).ThenInclude(r => r.Role);

    public static async Task<string> EndAsync(VfmsDbContext context, ApplicationUser trainer, DateOnly today, CancellationToken ct)
    {
        var hasGymMembership = await context.MemberMemberships.AnyAsync(m => m.MemberUserId == trainer.UserId &&
            m.PackageComponent.ComponentType == ComponentType.GYM &&
            (m.MembershipStatus == MembershipStatus.Active || m.MembershipStatus == MembershipStatus.Scheduled) &&
            m.StartDate <= today && m.EndDate >= today, ct);
        var newRoleName = hasGymMembership ? nameof(UserRole.Member) : nameof(UserRole.Customer);
        var newRoleId = await context.ApplicationRoles.Where(r => r.RoleName == newRoleName)
            .Select(r => r.Id).SingleAsync(ct);

        var linksToRemove = trainer.UserRoles.Where(r => r.RoleId != newRoleId &&
            (TrainerGymAccessRules.IsTrainerRole(r.Role.RoleName) || r.Role.RoleName is nameof(UserRole.Customer) or nameof(UserRole.Member)));
        context.ApplicationUserRoles.RemoveRange(linksToRemove.ToArray());
        if (!trainer.UserRoles.Any(r => r.RoleId == newRoleId))
        {
            var previous = await context.ApplicationUserRoles.IgnoreQueryFilters()
                .SingleOrDefaultAsync(r => r.UserId == trainer.UserId && r.RoleId == newRoleId, ct);
            if (previous is null)
                context.ApplicationUserRoles.Add(new ApplicationUserRole { UserId = trainer.UserId, RoleId = newRoleId });
            else
                previous.IsDeleted = false;
        }

        if (trainer.TrainerProfile is { } profile)
        {
            profile.IsActive = false;
            profile.AcceptingNewMembers = false;
        }
        trainer.AccessVersion++;
        return newRoleName;
    }
}
