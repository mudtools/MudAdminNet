namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 产生块向量时的 embedding 输入快照（FR-KB-02）：字段集合固定，落库为 <c>embedding_input_json</c>。
/// <para>
/// 用途是精确判定「换 embedding 模型 / 改文件名权重 / 换分词资产」后哪些块需要重算：
/// 比对 <see cref="Title"/>、<see cref="Fields"/>、<see cref="TitleWeight"/>、
/// <see cref="TokenizerAssetId"/>、<see cref="EmbeddingModelKey"/>、<see cref="Dimension"/> 即可。
/// </para>
/// <para>序列化统一走 <c>JsonDefaults.Storage</c>（camelCase），禁止在调用点自建 <c>JsonSerializerOptions</c>。</para>
/// </summary>
public sealed record AiKnowledgeEmbeddingInput(
    string Title,
    IReadOnlyList<string> Fields,
    double TitleWeight,
    string? TokenizerAssetId,
    string EmbeddingModelKey,
    int Dimension);
