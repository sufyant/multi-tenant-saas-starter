namespace Api.FullStackHost;

/// <summary>What the host takes from its environment: Clerk's issuer and secret key, and the web app's origin.</summary>
internal sealed record HostSettings(Uri Issuer, string SecretKey, Uri WebAppUrl);
