using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;

namespace VFMS.ClientTests;

/// <summary>Signed-in Member for components that read the current user from the authentication state.</summary>
internal sealed class TestAuthenticationStateProvider(string role = "Member") : AuthenticationStateProvider
{
    public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
        Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "member"), new Claim(ClaimTypes.Role, role)], "Test"))));
}

/// <summary>Does nothing: lets components with InputFile render without a browser.</summary>
internal sealed class TestJSRuntime : IJSRuntime
{
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => default;
}

internal sealed class TestNavigationManager : Microsoft.AspNetCore.Components.NavigationManager
{
    public TestNavigationManager() => Initialize("https://localhost/", "https://localhost/");

    protected override void NavigateToCore(string uri, bool forceLoad) { }
}
