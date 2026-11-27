using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Platform.Notifications.Push;

/// <summary>原生推送启动校验：关闭时不阻断；开启后至少一个供应商完整可用，已声明供应商必须配置完整。</summary>
public sealed class NativePushOptionsValidator : IValidateOptions<NativePushOptions>
{
    public ValidateOptionsResult Validate(string? name, NativePushOptions options)
    {
        if (!options.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        var errors = new List<string>();
        var fcm = options.Fcm;
        var apns = options.Apns;
        var fcmConfigured = fcm?.IsConfigured == true;
        var apnsConfigured = apns?.IsConfigured == true;

        if (!fcmConfigured && !apnsConfigured)
        {
            errors.Add("NativePush:Enabled=true 时必须至少配置 FCM 或 APNs 凭证");
            return ValidateOptionsResult.Fail(errors);
        }

        if (fcmConfigured)
        {
            ValidateFcm(fcm!, errors);
        }

        if (apnsConfigured)
        {
            ValidateApns(apns!, errors);
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static void ValidateFcm(NativePushFcmOptions options, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(options.ProjectId))
        {
            errors.Add("NativePush:Fcm:ProjectId 不能为空");
        }
        else if (!NativePushValidation.IsValidProjectId(options.ProjectId))
        {
            errors.Add("NativePush:Fcm:ProjectId 格式非法（仅允许小写字母、数字和连字符）");
        }

        if (string.IsNullOrWhiteSpace(options.ClientEmail))
        {
            errors.Add("NativePush:Fcm:ClientEmail 不能为空");
        }
        else if (!NativePushValidation.IsValidClientEmail(options.ClientEmail))
        {
            errors.Add("NativePush:Fcm:ClientEmail 格式非法");
        }

        if (string.IsNullOrWhiteSpace(options.PrivateKey))
        {
            errors.Add("NativePush:Fcm:PrivateKey 不能为空");
        }
        else if (!NativePushValidation.IsValidPrivateKey(options.PrivateKey))
        {
            errors.Add("NativePush:Fcm:PrivateKey 必须是有效的 P-256 PEM 私钥");
        }

        if (!NativePushValidation.IsValidHttpsUri(options.TokenUri))
        {
            errors.Add("NativePush:Fcm:TokenUri 必须是无查询参数的 HTTPS 地址");
        }
    }

    private static void ValidateApns(NativePushApnsOptions options, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(options.TeamId))
        {
            errors.Add("NativePush:Apns:TeamId 不能为空");
        }
        else if (!NativePushValidation.IsValidProviderIdentifier(options.TeamId))
        {
            errors.Add("NativePush:Apns:TeamId 格式非法");
        }

        if (string.IsNullOrWhiteSpace(options.KeyId))
        {
            errors.Add("NativePush:Apns:KeyId 不能为空");
        }
        else if (!NativePushValidation.IsValidProviderIdentifier(options.KeyId))
        {
            errors.Add("NativePush:Apns:KeyId 格式非法");
        }

        if (string.IsNullOrWhiteSpace(options.PrivateKey))
        {
            errors.Add("NativePush:Apns:PrivateKey 不能为空");
        }
        else if (!NativePushValidation.IsValidPrivateKey(options.PrivateKey))
        {
            errors.Add("NativePush:Apns:PrivateKey 必须是有效的 P-256 PEM 私钥");
        }

        if (string.IsNullOrWhiteSpace(options.BundleId))
        {
            errors.Add("NativePush:Apns:BundleId 不能为空");
        }
        else if (!NativePushValidation.IsValidBundleId(options.BundleId))
        {
            errors.Add("NativePush:Apns:BundleId 格式非法");
        }

        if (!NativePushValidation.IsValidHost(options.Host))
        {
            errors.Add("NativePush:Apns:Host 必须是合法主机名");
        }
    }
}