using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.Retrieval;

/// <summary>
/// 关键词通道查询期归一与同义扩展：简繁字形映射 + 配置同义词组。
/// <para>
/// 只作用于查询侧切词（<see cref="AiKnowledgeKeywordSearch.Tokenize"/> /
/// <see cref="AiKnowledgeKeywordSearch.FullTextTerms"/>），保证 FTS/LIKE 与内存打分使用同一份词项口径；
/// 索引侧不重复存储同义词，避免关键词字段膨胀。
/// </para>
/// </summary>
public sealed class AiKeywordQueryNormalizer(IOptions<AiRagOptions> ragOptions)
{
    /// <summary>常用繁体→简体单字映射（轻量表，覆盖知识库高频字形）。</summary>
    private static readonly Dictionary<char, char> TraditionalToSimplified = BuildTraditionalMap();

    private readonly AiRagKeywordScoringOptions _options = ragOptions.Value.KeywordScoring;
    private readonly Dictionary<string, string[]> _synonymGroups =
        BuildSynonymGroups(ragOptions.Value.KeywordScoring.SynonymGroups);

    /// <summary>是否启用简繁归一。</summary>
    public bool NormalizesTraditional => _options.NormalizeTraditionalChinese;

    /// <summary>把文本中的繁体字形替换为简体；未启用或无需替换时返回原文。</summary>
    public string Normalize(string? text)
    {
        if (!_options.NormalizeTraditionalChinese || string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }
        var changed = false;
        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (TraditionalToSimplified.TryGetValue(character, out var simplified))
            {
                builder.Append(simplified);
                changed = true;
            }
            else
            {
                builder.Append(character);
            }
        }
        return changed ? builder.ToString() : text;
    }

    /// <summary>返回词项及其同义词（含自身，去重、保持原序）；无同义词配置时仅返回自身。</summary>
    public IReadOnlyList<string> Expand(string term)
    {
        if (_synonymGroups.Count == 0 || string.IsNullOrWhiteSpace(term))
        {
            return [term];
        }
        var expanded = new List<string> { term };
        foreach (var group in _synonymGroups.Values)
        {
            if (Array.Exists(group, item => string.Equals(item, term, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var item in group)
                {
                    if (!expanded.Contains(item, StringComparer.OrdinalIgnoreCase))
                    {
                        expanded.Add(item);
                    }
                }
                break;
            }
        }
        return expanded;
    }

    private static Dictionary<string, string[]> BuildSynonymGroups(IReadOnlyList<string>? groups)
    {
        var result = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (groups is null)
        {
            return result;
        }
        foreach (var raw in groups)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }
            var members = raw.Split(',', '，', '|', '、')
                .Select(static item => item.Trim())
                .Where(static item => item.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (members.Length < 2)
            {
                continue;
            }
            foreach (var member in members)
            {
                result[member] = members;
            }
        }
        return result;
    }

    private static Dictionary<char, char> BuildTraditionalMap()
    {
        const string pairs =
            "萬万與与醜丑專专業业叢丛東东絲丝丟丢兩两嚴严喪丧個个豐丰臨临為为麗丽舉举義义烏乌樂乐喬乔習习鄉乡書书買买亂乱爭争於于虧亏雲云亞亚產产畝亩親亲億亿從从倉仓儀仪們们價价眾众優优會会傘伞偉伟傳传傷伤倫伦偽伪體体餘余傭佣俠侠偵侦側侧僑侨倆俩儉俭債债傾倾僅仅僕仆衛卫韓韩國国圓圆圖图團团廠厂孫孙學学寧宁寶宝實实審审寫写寬宽將将莊庄慶庆劉刘寧宁廣广張张術术廠厂後后敵敌恆恒靜静頹颓餘余魚鱼鳥鸟點点黨党";
        var map = new Dictionary<char, char>();
        for (var index = 0; index + 1 < pairs.Length; index += 2)
        {
            var traditional = pairs[index];
            var simplified = pairs[index + 1];
            if (traditional != simplified)
            {
                map[traditional] = simplified;
            }
        }
        return map;
    }
}
