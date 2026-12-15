namespace VPNRouter.Headless;

/// <summary>
/// Domain exception representing structured protocol and backend errors.
/// Error messages are sanitized and safe for client consumption without secret leakage.
/// Public SafeMessage is guaranteed to use fixed safe mappings only, preventing dynamic field/input echoing.
/// </summary>
public class RouterException : Exception
{
    public string Code { get; }
    public string SafeMessage => GetSafeMessage(Code);

    public RouterException(string code, string? customSafeMessage = null, Exception? innerException = null)
        : base(customSafeMessage ?? GetSafeMessage(code), innerException)
    {
        Code = string.IsNullOrWhiteSpace(code) ? "internal_error" : code;
    }

    public static string GetSafeMessage(string code) => code switch
    {
        "invalid_request" => "The request is malformed or invalid.",
        "invalid_argument" => "One or more arguments are invalid.",
        "payload_too_large" => "Input frame exceeds maximum allowed size.",
        "depth_limit_exceeded" => "JSON nesting exceeds maximum allowed depth.",
        "duplicate_key" => "Duplicate JSON object key detected.",
        "invalid_id" => "Request id must be 1-64 ASCII alphanumeric or hyphen characters.",
        "invalid_version" => "Unsupported protocol version.",
        "unknown_method" => "Unknown method requested.",
        "busy" => "Another operation is currently in progress.",
        "conflict" => "Configuration revision mismatch.",
        "not_removable" => "This server cannot be removed individually. Manage its subscription instead.",
        "not_found" => "The requested item was not found.",
        "no_verified_server" => "No subscription server passed HTTPS verification.",
        "cancelled" => "The operation was cancelled.",
        "unavailable" => "The requested service or feature is unavailable.",
        "unsupported" => "The requested operation or parameter is unsupported.",
        "retired_transport" => "Slipstream (dns-tunnel) is no longer supported. Choose another server.",
        "subscription_refresh_failed" => "Subscription refresh failed or returned no usable servers. Cached servers were kept.",
        "subscription_chain_unsupported" => "The subscription uses an unsupported proxy chain. Its cached servers were removed.",
        "storage_error" => "A configuration storage error occurred.",
        "connect_failed" => "Failed to initiate VPN connection.",
        "connection_lost" => "The active VPN connection could not be confirmed.",
        "apply_failed" => "The VPN could not switch to the selected server.",
        "vpn_conflict" => "Another VPN already routes all traffic. Turn it off before connecting.",
        "stop_failed" => "Failed to stop VPN connection.",
        "internal_error" => "An internal error occurred.",
        _ => "An error occurred."
    };
}
