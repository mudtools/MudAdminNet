namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval.Stages;

/// <summary>不采集追踪的空实现：IncludeTrace=false 时零对象分配、零额外查询。</summary>
internal sealed class NoOpRetrievalTraceSink : IRetrievalTraceSink
{
    public static readonly NoOpRetrievalTraceSink Instance = new();

    private NoOpRetrievalTraceSink()
    {
    }

    public void AddChannel(string channel, int hitCount, string? fallbackReason = null)
    {
    }

    public void AddStage(string stage, int before, int after, string? note = null)
    {
    }
}
