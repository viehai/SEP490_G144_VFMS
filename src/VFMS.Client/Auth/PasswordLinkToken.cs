using System.Text.RegularExpressions;
using VFMS.Contracts.Common;

namespace VFMS.Client.Auth;

internal static class PasswordLinkToken
{
    public static string? FromFragment(string? fragment)
    {
        const string prefix = "#token=";
        if (fragment is null || !fragment.StartsWith(prefix, StringComparison.Ordinal))
            return null;

        var token = Uri.UnescapeDataString(fragment[prefix.Length..]);
        return Regex.IsMatch(token, PasswordPolicyRules.HexTokenPattern) ? token : null;
    }
}
