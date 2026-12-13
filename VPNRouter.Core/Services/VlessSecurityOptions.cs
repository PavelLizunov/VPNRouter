namespace VPNRouter.Core.Services;

internal sealed class UnsupportedServerOptionException(string option)
    : FormatException(Localization.Strings.Ru
        ? $"Клиент не поддерживает параметр {option}."
        : $"Unsupported server option: {option}.");

internal static class VlessSecurityOptions
{
    internal const string Security = "VLESS security";
    internal const string Encryption = "VLESS encryption";
    internal const string PostQuantumVerification = "VLESS pqv";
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
