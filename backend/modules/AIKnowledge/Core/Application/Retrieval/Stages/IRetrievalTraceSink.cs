namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>检索链路追踪出口：采集器与空实现共同遵守，普通对话链路使用零分配空实现。</summary>
public interface IRetrievalTraceSink
{
    void AddChannel(string channel, int hitCount, string? fallbackReason = null);

    void AddStage(string stage, int before, int after, string? note = null);
}
