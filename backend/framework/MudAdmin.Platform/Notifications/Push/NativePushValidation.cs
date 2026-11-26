using System.Security.Cryptography;

namespace MudAdmin.Platform.Notifications.Push;

/// <summary>原生推送配置与目标的严格校验，避免把未校验文本拼入 URL 或请求头。</summary>
internal static class NativePushValidation
{
    public static bool IsValidProjectId(string? value)
    {
        if (value is null || value.Length is < 6 or > 30 || !IsLowerAsciiLetter(value[0]))
        {
            return false;
        }

        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            var valid = IsLowerAsciiLetter(character) || char.IsAsciiDigit(character);
            if (index > 0 && index < value.Length - 1 && character == '-')
            {
                valid = true;
            }

            if (!valid)
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsValidClientEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 320 || value.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var separator = value.IndexOf('@');
        return separator > 0
               && separator == value.LastIndexOf('@')
               && separator < value.Length - 1
               && IsValidDnsName(value[(separator + 1)..]);
    }

    public static bool IsValidProviderIdentifier(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 64)
        {
            return false;
        }

        return value.All(character => IsLowerAsciiLetter(character) || IsUpperAsciiLetter(character)
                                                                         || char.IsAsciiDigit(character));
    }

    public static bool IsValidBundleId(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 255 || !value.Contains('.'))
        {
            return false;
        }

        return value.Split('.').All(IsValidDnsLabel);
    }

    public static bool IsValidHost(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 253 || !value.Contains('.'))
        {
            return false;
        }

        return value.Split('.').All(IsValidDnsLabel);
    }

    public static bool IsValidHttpsUri(string? value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
               && uri.Scheme == Uri.UriSchemeHttps
               && string.IsNullOrEmpty(uri.UserInfo)
               && string.IsNullOrEmpty(uri.Query)
               && string.IsNullOrEmpty(uri.Fragment)
               && IsValidHost(uri.Host);
    }

    public static bool IsValidDeviceToken(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length is < 32 or > 256 || value.Length % 2 != 0)
        {
            return false;
        }

        return value.All(Uri.IsHexDigit);
    }

    public static bool IsValidPrivateKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        try
        {
            using var key = NativePushJwt.CreatePrivateKey(value);
            return true;
        }
        catch (Exception exception) when (exception is CryptographicException or ArgumentException)
        {
            return false;
        }
    }

    private static bool IsValidDnsName(string value)
        => value.Length <= 253 && value.Split('.').All(IsValidDnsLabel);

    private static bool IsValidDnsLabel(string value)
    {
        if (value.Length is 0 or > 63)
        {
            return false;
        }

        return IsAsciiAlphaNumeric(value[0])
               && IsAsciiAlphaNumeric(value[^1])
               && value.All(character => IsAsciiAlphaNumeric(character) || character == '-');
    }

    private static bool IsAsciiAlphaNumeric(char character)
        => IsLowerAsciiLetter(character) || IsUpperAsciiLetter(character) || char.IsAsciiDigit(character);

    private static bool IsLowerAsciiLetter(char character) => character is >= 'a' and <= 'z';

    private static bool IsUpperAsciiLetter(char character) => character is >= 'A' and <= 'Z';
}