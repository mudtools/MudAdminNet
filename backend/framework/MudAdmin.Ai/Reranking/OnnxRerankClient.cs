using System.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Reranking;

/// <summary>
/// 本地 ONNX 交叉编码器重排（XLM-R：<c>input_ids/attention_mask → logits</c>），替代远程 <c>/rerank</c> 端点。
/// <para>
/// 模型标识由 <see cref="AiRagOptions.OnnxRerankModelKey"/> 约定；命中该标识时由
/// <see cref="RerankClientRouter"/> 路由到本实现，不查库、不消耗模型配额。
/// 模型与 SentencePiece 分词器按部署配置懒加载并单例复用；加载失败或文件缺失抛业务异常，
/// 检索器据此降级为融合原顺序。
/// </para>
/// </summary>
public sealed partial class OnnxRerankClient(
    IOptions<AiOptions> options,
    ILogger<OnnxRerankClient> logger) : IRerankClient, IDisposable
{
    // XLM-R / BGE reranker 的特殊 token 约定：<s>=0, <pad>=1, </s>=2, <unk>=3, <mask>=4
    private const int BosId = 0;
    private const int PadId = 1;
    private const int EosId = 2;
    private const int UnkId = 3;
    private const int MaskId = 4;
    private const int SpecialTokenCount = 4;

    private readonly object gate = new();
    private ModelResources? resources;
    private string? resourcesSignature;

    public Task<AiRerankResult> RerankAsync(string modelKey, string query, IReadOnlyList<string> documents,
        int topN, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            throw new DomainException("重排查询文本不能为空");
        }
        if (documents.Count == 0)
        {
            return Task.FromResult(new AiRerankResult([]));
        }

        var rag = options.Value.Rag;
        if (!rag.OnnxRerankEnabled)
        {
            throw new ServiceException("本地 ONNX 重排未启用（Ai:Rag:OnnxRerankEnabled）");
        }
        if (!string.Equals(modelKey, rag.OnnxRerankModelKey, StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException($"本地 ONNX 重排模型标识不匹配（期望 {rag.OnnxRerankModelKey}）");
        }

        var model = EnsureResources(rag);
        var maxLength = Math.Clamp(rag.OnnxRerankMaxLength, 8, 8192);
        var batchSize = Math.Clamp(rag.OnnxRerankBatchSize, 1, 64);
        var queryIds = model.Tokenizer.EncodeToIds(query, addBeginningOfSentence: false,
            addEndOfSentence: false, considerPreTokenization: true, considerNormalization: true);
        var items = new List<AiRerankItem>(documents.Count);
        var startedAt = Stopwatch.GetTimestamp();

        for (var offset = 0; offset < documents.Count; offset += batchSize)
        {
            ct.ThrowIfCancellationRequested();
            var count = Math.Min(batchSize, documents.Count - offset);
            var sequences = new long[count][];
            var width = 0;
            for (var index = 0; index < count; index++)
            {
                sequences[index] = BuildPair(queryIds, documents[offset + index], model.Tokenizer, maxLength);
                width = Math.Max(width, sequences[index].Length);
            }

            var inputIds = new DenseTensor<long>(new[] { count, width });
            var attentionMask = new DenseTensor<long>(new[] { count, width });
            for (var row = 0; row < count; row++)
            {
                var sequence = sequences[row];
                for (var column = 0; column < width; column++)
                {
                    var hasToken = column < sequence.Length;
                    inputIds[row, column] = hasToken ? sequence[column] : PadId;
                    attentionMask[row, column] = hasToken ? 1 : 0;
                }
            }

            var inputs = new[]
            {
                NamedOnnxValue.CreateFromTensor("input_ids", inputIds),
                NamedOnnxValue.CreateFromTensor("attention_mask", attentionMask)
            };
            using var results = model.Session.Run(inputs);
            var logits = results.First(result => result.Name == "logits").AsTensor<float>();
            for (var row = 0; row < count; row++)
            {
                var logit = logits.Dimensions.Length == 1 ? logits[row] : logits[row, 0];
                items.Add(new AiRerankItem(offset + row, Sigmoid(logit)));
            }
        }

        // CA1873：Debug 级日志，禁用时避免无谓计算耗时
        if (logger.IsEnabled(LogLevel.Debug))
        {
            var elapsedMs = (long)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
            Log.LogCompleted(logger, modelKey, documents.Count, elapsedMs);
        }
        return Task.FromResult(new AiRerankResult(items));
    }

    /// <summary>构造 XLM-R 句对：<c>&lt;s&gt; query &lt;/s&gt;&lt;/s&gt; document &lt;/s&gt;</c>，超长按“先截长边”规则收敛。</summary>
    private static long[] BuildPair(IReadOnlyList<int> queryIds, string document, SentencePieceTokenizer tokenizer,
        int maxLength)
    {
        var documentIds = tokenizer.EncodeToIds(document, addBeginningOfSentence: false,
            addEndOfSentence: false, considerPreTokenization: true, considerNormalization: true);
        var budget = Math.Max(1, maxLength - SpecialTokenCount);
        var queryLength = queryIds.Count;
        var documentLength = documentIds.Count;
        var overflow = queryLength + documentLength - budget;
        if (overflow > 0)
        {
            var trimQuery = Math.Min(overflow, queryLength);
            queryLength -= trimQuery;
            overflow -= trimQuery;
            if (overflow > 0)
            {
                documentLength = Math.Max(0, documentLength - overflow);
            }
        }

        var ids = new long[queryLength + documentLength + SpecialTokenCount];
        var cursor = 0;
        ids[cursor++] = BosId;
        for (var index = 0; index < queryLength; index++)
        {
            ids[cursor++] = queryIds[index];
        }
        ids[cursor++] = EosId;
        ids[cursor++] = EosId;
        for (var index = 0; index < documentLength; index++)
        {
            ids[cursor++] = documentIds[index];
        }
        ids[cursor] = EosId;
        return ids;
    }

    private static double Sigmoid(float logit)
    {
        var value = 1d / (1d + Math.Exp(-logit));
        return double.IsFinite(value) ? Math.Clamp(value, 0d, 1d) : 0d;
    }

    /// <summary>按配置签名缓存会话与分词器；路径或线程数变化时重建。</summary>
    private ModelResources EnsureResources(AiRagOptions rag)
    {
        var modelPath = rag.OnnxRerankModelPath?.Trim();
        var tokenizerPath = rag.OnnxRerankTokenizerPath?.Trim();
        if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
        {
            throw new ServiceException($"本地 ONNX 重排模型文件不存在：{modelPath}");
        }
        if (string.IsNullOrWhiteSpace(tokenizerPath) || !File.Exists(tokenizerPath))
        {
            throw new ServiceException($"本地 ONNX 重排分词器文件不存在：{tokenizerPath}");
        }

        var signature = $"{modelPath}|{tokenizerPath}|{rag.OnnxRerankIntraOpThreads}";
        lock (gate)
        {
            if (resources is not null && resourcesSignature == signature)
            {
                return resources;
            }
            resources?.Dispose();
            resources = ModelResources.Load(modelPath, tokenizerPath, rag.OnnxRerankIntraOpThreads);
            resourcesSignature = signature;
            Log.LogLoaded(logger, modelPath, tokenizerPath);
            return resources;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            resources?.Dispose();
            resources = null;
        }
    }

    private sealed class ModelResources(InferenceSession session, SentencePieceTokenizer tokenizer) : IDisposable
    {
        public InferenceSession Session { get; } = session;

        public SentencePieceTokenizer Tokenizer { get; } = tokenizer;

        public static ModelResources Load(string modelPath, string tokenizerPath, int intraOpThreads)
        {
            var sessionOptions = new SessionOptions
            {
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
            };
            if (intraOpThreads > 0)
            {
                sessionOptions.IntraOpNumThreads = intraOpThreads;
            }
            var session = new InferenceSession(modelPath, sessionOptions);
            try
            {
                var specialTokens = new Dictionary<string, int>(StringComparer.Ordinal)
                {
                    ["<s>"] = BosId,
                    ["<pad>"] = PadId,
                    ["</s>"] = EosId,
                    ["<unk>"] = UnkId,
                    ["<mask>"] = MaskId
                };
                using var stream = File.OpenRead(tokenizerPath);
                var tokenizer = SentencePieceTokenizer.Create(stream, addBeginningOfSentence: false,
                    addEndOfSentence: false, specialTokens);
                return new ModelResources(session, tokenizer);
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        public void Dispose() => Session.Dispose();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "本地 ONNX 重排模型已加载：{ModelPath}（分词器 {TokenizerPath}）")]
        public static partial void LogLoaded(ILogger logger, string modelPath, string tokenizerPath);

        [LoggerMessage(Level = LogLevel.Debug,
            Message = "本地 ONNX 重排模型 {ModelKey} 完成 {CandidateCount} 条候选，耗时 {ElapsedMilliseconds} ms")]
        public static partial void LogCompleted(ILogger logger, string? modelKey, int candidateCount,
            long elapsedMilliseconds);
    }
}
