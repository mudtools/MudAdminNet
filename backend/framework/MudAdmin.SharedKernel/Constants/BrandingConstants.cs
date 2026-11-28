namespace MudAdmin.SharedKernel.Constants;

public static class BrandingConstants
{
    public const string ProductName = "MudAdmin.net";
    public const string AdminAppName = ProductName + " 管理端";
    public const string BizAppName = ProductName + " 业务平台端";
    public const string MobileAppName = ProductName + " APP端";

    public static string ResolveClientName(string? clientKey) => clientKey switch
    {
        "admin" => AdminAppName,
        "biz" => BizAppName,
        "app" => MobileAppName,
        _ => clientKey ?? ProductName
    };
}
