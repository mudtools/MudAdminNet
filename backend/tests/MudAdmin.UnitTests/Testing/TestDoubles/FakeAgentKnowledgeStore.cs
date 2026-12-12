using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.UnitTests.Testing.TestDoubles;

internal sealed class FakeAgentKnowledgeStore : IAiAgentKnowledgeStore
{
    private readonly Dictionary<long, IReadOnlyList<long>> _refs = [];

    public Task EnsureSchemaAsync(CancellationToken ct = default) => Task.CompletedTask;

    public Task ReplaceAsync(long agentVersionId, IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct = default)
    {
        _refs[agentVersionId] = knowledgeIds.Distinct().Order().ToArray();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<long>> GetIdsAsync(long agentVersionId, CancellationToken ct = default)
        => Task.FromResult(_refs.TryGetValue(agentVersionId, out var ids) ? ids : []);

    public Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> GetIdsByVersionsAsync(
        IReadOnlyCollection<long> agentVersionIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<long, IReadOnlyList<long>>>(agentVersionIds
            .Where(_refs.ContainsKey).ToDictionary(id => id, id => _refs[id]));

    public Task<IReadOnlyList<long>> ListPublishedKnowledgeIdsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<long>>([]);

    public Task<IReadOnlyDictionary<long, AiKnowledgeReferenceSummary>> GetReferenceSummariesAsync(
        IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        var result = knowledgeIds.Distinct().ToDictionary(knowledgeId => knowledgeId, knowledgeId =>
        {
            var versionIds = _refs.Where(pair => pair.Value.Contains(knowledgeId))
                .Select(pair => pair.Key).Order().ToArray();
            var references = versionIds.Select((versionId, index) =>
                new AiAgentVersionReference(0, "fake", "Fake", versionId, index + 1, "Draft")).ToArray();
            return new AiKnowledgeReferenceSummary(knowledgeId, references.Length, 0, 0, [], references, []);
        });
        return Task.FromResult<IReadOnlyDictionary<long, AiKnowledgeReferenceSummary>>(result);
    }
}
