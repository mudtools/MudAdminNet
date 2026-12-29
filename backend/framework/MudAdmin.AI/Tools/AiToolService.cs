using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.AI.Tools;

/// <summary>
/// 内置工具实现（Agent 的 AIFunction 与 MCP 的 McpServerTool 共用）：
/// 只读当前请求上下文与时钟，不触达数据库，适合做 AI/MCP 连通性验证。
/// </summary>
public sealed class AiToolService(ICurrentUser currentUser, TimeProvider timeProvider) : IAiToolService
{
    private static readonly JsonSerializerOptions SerializerOptions =
        JsonDefaults.CreateWeb(options => options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

    public string GetCurrentUserJson()
    {
        var loginUser = currentUser.LoginUser;
        object payload;
        if (loginUser is null)
        {
            payload = new { message = "当前请求未绑定登录用户" };
        }
        else
        {
            payload = new
            {
                userId = loginUser.UserId,
                username = loginUser.Username,
                nickname = loginUser.Nickname,
                deptId = loginUser.DeptId
            };
        }

        return JsonSerializer.Serialize(payload, SerializerOptions);
    }

    public string GetServerTimeJson()
    {
        var now = timeProvider.GetLocalNow();
        return JsonSerializer.Serialize(new
        {
            iso = now.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.CurrentCulture),
            offsetMinutes = (int)now.Offset.TotalMinutes,
            timeZone = TimeZoneInfo.Local.Id
        }, SerializerOptions);
    }
}
