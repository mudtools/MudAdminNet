using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.UnitTests.Testing;

/// <summary>测试侧复用配置归一入口，避免测试自行复制业务规则。</summary>
internal static class AiAgentConfigCodecAccess
{
    public static (string Json, string Hash) SerializeDraft(AiAgentDraftConfig config)
    {
        var json = AiAgentConfigJson.Serialize(config);
        return (json, AiAgentConfigJson.ComputeHash(json));
    }
}
