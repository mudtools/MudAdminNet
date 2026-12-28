namespace MudAdmin.AI.Chat.Turns;

/// <summary>模型运行护栏参数：随单次尝试下发，控制步骤上限收口与首次强制检索。</summary>
internal sealed record AiRunGuardOptions
{
    public string? ModelKey { get; init; }

    public int MaxModelSteps { get; init; } = 20;

    public bool EnableStepGuard { get; init; } = true;

    public bool ForceFirstRetrieval { get; init; }

    public string ForcedFirstToolName { get; init; } = "search_knowledge";
}
