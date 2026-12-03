using System.Text;

namespace Api.FullStackHost;

/// <summary>
/// The issuer of an instance's session tokens, from its publishable key: <c>pk_test_</c> or <c>pk_live_</c>, then the instance's Frontend
/// API host and a <c>$</c> in base64 (Clerk, "Publishable key").
/// </summary>
internal static class ClerkIssuer
{
    public static Uri Of(string publishableKey)
    {
        var encoded = publishableKey[(publishableKey.IndexOf('_', 3) + 1)..];
        var padded = encoded.PadRight(encoded.Length + ((4 - (encoded.Length % 4)) % 4), '=');
        var host = Encoding.UTF8.GetString(Convert.FromBase64String(padded)).TrimEnd('$');
        return new Uri($"https://{host}");
    }
}
