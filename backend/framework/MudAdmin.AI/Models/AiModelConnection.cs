using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Net.Http;

using Microsoft.Extensions.Options;

using OpenAI;

using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.AI.Models;

internal static class AiModelConnection
{
    private const string KeylessPlaceholder = "EMPTY";

    public static OpenAIClient Create(AiModelDescriptor model, AiOptions settings, HttpClient httpClient)
    {
        if (string.IsNullOrWhiteSpace(model.BaseUrl))
        {
            throw new ServiceException($"AI 模型「{model.DisplayName}」未配置端点，请联系管理员维护");
        }

        var timeoutSeconds = Math.Max(AiOptions.MinTimeoutSeconds,
            Math.Min(model.TimeoutSeconds, settings.TimeoutSeconds));
        return new OpenAIClient(new ApiKeyCredential(ResolveApiKey(model)), new OpenAIClientOptions
        {
            Endpoint = new Uri(model.BaseUrl),
            NetworkTimeout = TimeSpan.FromSeconds(timeoutSeconds),
            Transport = new HttpClientPipelineTransport(httpClient)
        });
    }

    public static int GetTimeoutSeconds(AiModelDescriptor model, AiOptions settings)
        => Math.Max(AiOptions.MinTimeoutSeconds, Math.Min(model.TimeoutSeconds, settings.TimeoutSeconds));

    internal static string ResolveApiKey(AiModelDescriptor model)
    {
        if (!string.IsNullOrWhiteSpace(model.ApiKey))
        {
            return model.ApiKey;
        }
        if (IsLocalEndpoint(new Uri(model.BaseUrl)))
        {
            return KeylessPlaceholder;
        }
        throw new ServiceException($"AI 模型「{model.DisplayName}」未配置密钥，请联系管理员维护");
    }

    private static bool IsLocalEndpoint(Uri uri)
    {
        if (uri.IsLoopback)
        {
            return true;
        }
        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip))
        {
            return IPAddress.IsLoopback(ip) || PublicAddressGuard.IsPrivate(ip);
        }
        return !uri.Host.Contains('.') || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
    }
}
