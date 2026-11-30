using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace VFMS.API.Realtime;

/// <summary>Sends small "something changed" pings; clients re-read their own data over REST.</summary>
[Authorize]
public sealed class RealtimeHub : Hub;

/// <summary>Targets a user's pings by the JWT subject, which is the account's UserId.</summary>
public sealed class SubjectUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) =>
        connection.User?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? connection.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
}
