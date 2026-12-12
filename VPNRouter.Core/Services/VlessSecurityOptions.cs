namespace VPNRouter.Core.Services;

internal static class VlessSecurityOptions
{
    internal const string Security = "VLESS security";
    internal const string Encryption = "VLESS encryption";
    internal const string PostQuantumVerification = "VLESS pqv";
    internal const string Tls = "VLESS TLS options";
    internal const string Reality = "VLESS Reality options";
    internal const string Utls = "VLESS uTLS options";

    internal static bool IsRejection(string? option) =>
        option is Security or Encryption or PostQuantumVerification or Tls or Reality or Utls;

    internal static string? PreferRejection(string? first, string? next) =>
        first == null || !IsRejection(first) && IsRejection(next) ? next : first;

    internal static bool IsNone(string? value) => string.Equals(value, "none", StringComparison.OrdinalIgnoreCase);

    internal static bool IsPostQuantumVerification(string name) =>
        name.Equals("pqv", StringComparison.OrdinalIgnoreCase) ||
        name.Replace("-", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal)
            .Equals("mldsa65verify", StringComparison.OrdinalIgnoreCase);

    internal static string ReadMode(string? value) => value?.ToLowerInvariant() switch
    {
        "none" => "none",
        "tls" => "tls",
        "reality" => "reality",
        _ => throw new UnsupportedServerOptionException(Security)
    };
}
