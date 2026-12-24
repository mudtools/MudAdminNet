using System.Text.Json;

namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>
/// 执行器参数语义契约校验器（GAP-5）：解析 JSON Schema 子集并校验执行参数。
/// 服务四个入口：执行器注册期自检（启动即失败）、AI 提案预检、新建/修改命令落库前校验、表单校验。
/// 支持的关键词：type(object/string/number/integer/boolean/array)、properties、required、enum、
/// minimum/maximum、pattern、additionalProperties=false。
/// </summary>
public static partial class JobParameterSchemaValidator
{
    /// <summary>无参执行器的标准契约：任意键都不允许</summary>
    public const string NoParametersSchema = "{\"type\":\"object\",\"additionalProperties\":false}";

    /// <summary>正则求值超时：pattern 来自执行器契约，必须限制回溯时间</summary>
    private const int PatternTimeoutMs = 200;

    /// <summary>解析并校验参数，返回中文问题列表（空 = 通过）</summary>
    public static IReadOnlyList<JobParameterValidationIssue> Validate(string? schemaJson, string? jobParams)
    {
        if (string.IsNullOrWhiteSpace(schemaJson))
        {
            return [];
        }

        if (!TryParseSchema(schemaJson, out var schema, out var error))
        {
            return [new JobParameterValidationIssue("$", error!)];
        }

        var (parameters, isObject) = ParseParameters(jobParams);
        if (!isObject)
        {
            return [new JobParameterValidationIssue("$", "执行参数必须是 JSON 对象")];
        }

        return ValidateObject(schema!.RootElement, parameters);
    }

    /// <summary>契约能否被解析（注册期自检用；失败即启动失败）</summary>
    public static bool TryParseSchema(string schemaJson, out JsonDocument? schema, out string? error)
    {
        try
        {
            schema = JsonDocument.Parse(schemaJson);
            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            schema = null;
            error = $"执行器参数契约不是合法 JSON：{ex.Message}";
            return false;
        }
    }

    /// <summary>注册期自检：CustomSchedulable 执行器必须声明可解析契约</summary>
    public static void EnsureDeclared(JobExecutorDescriptor descriptor)
    {
        if (!descriptor.CustomSchedulable)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(descriptor.ParamsSchema))
        {
            throw new InvalidOperationException(
                $"执行器 {descriptor.Name} 已开放自定义调度，必须声明 ParamsSchema 参数契约");
        }

        if (!TryParseSchema(descriptor.ParamsSchema, out _, out var error))
        {
            throw new InvalidOperationException($"执行器 {descriptor.Name} 的 ParamsSchema 非法：{error}");
        }
    }

    /// <summary>
    /// 解析执行参数：空文本等价于空对象（只会在有 required 时报缺参，不会误报“不是对象”）；
    /// 非对象或非法 JSON 返回 <paramref name="isObject"/> = false。
    /// </summary>
    private static (JsonElement Parameters, bool IsObject) ParseParameters(string? jobParams)
    {
        if (string.IsNullOrWhiteSpace(jobParams))
        {
            return (EmptyObject, true);
        }

        try
        {
            using var document = JsonDocument.Parse(jobParams);
            var root = document.RootElement.Clone();
            return root.ValueKind == JsonValueKind.Object ? (root, true) : (root, false);
        }
        catch (JsonException)
        {
            return (default, false);
        }
    }

    /// <summary>空参数对象（静态初始化一次，避免每次校验重复分配）</summary>
    private static readonly JsonElement EmptyObject = JsonElement.Parse("{}");

    private static List<JobParameterValidationIssue> ValidateObject(JsonElement schema, JsonElement parameters)
    {
        var issues = new List<JobParameterValidationIssue>();
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return [new JobParameterValidationIssue("$", "参数契约根节点必须是对象")];
        }

        // 未声明 properties 时按“零白名单”处理：无参执行器的标准契约就是 {"type":"object","additionalProperties":false}
        if (schema.TryGetProperty("additionalProperties", out var additional)
            && additional.ValueKind == JsonValueKind.False)
        {
            var allowed = schema.TryGetProperty("properties", out var properties)
                       && properties.ValueKind == JsonValueKind.Object
                ? properties.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal)
                : [];

            foreach (var name in parameters.EnumerateObject().Select(property => property.Name))
            {
                if (!allowed.Contains(name))
                {
                    issues.Add(new JobParameterValidationIssue($"$.{name}", $"不允许的参数键：{name}"));
                }
            }
        }

        if (schema.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in required.EnumerateArray())
            {
                var name = item.GetString();
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                if (!parameters.EnumerateObject().Any(property => property.NameEquals(name!)))
                {
                    issues.Add(new JobParameterValidationIssue($"$.{name}", $"缺少必填参数：{name}"));
                }
            }
        }

        if (!schema.TryGetProperty("properties", out var props) || props.ValueKind != JsonValueKind.Object)
        {
            return issues;
        }

        foreach (var property in props.EnumerateObject())
        {
            var path = $"$.{property.Name}";
            if (!parameters.TryGetProperty(property.Name, out var value))
            {
                continue;
            }

            issues.AddRange(ValidateValue(property.Value, value, path));
        }

        return issues;
    }

    private static IEnumerable<JobParameterValidationIssue> ValidateValue(JsonElement rule, JsonElement value, string path)
    {
        if (rule.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        if (rule.TryGetProperty("type", out var typeElement) && typeElement.ValueKind == JsonValueKind.String)
        {
            var expected = typeElement.GetString();
            if (!MatchesType(expected, value))
            {
                yield return new JobParameterValidationIssue(path, $"{path} 应为 {expected} 类型");
                yield break;
            }
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString() ?? string.Empty;
            if (rule.TryGetProperty("pattern", out var pattern)
                && pattern.ValueKind == JsonValueKind.String)
            {
                var expression = pattern.GetString()!;
                string? issue = null;
                try
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(
                        text, expression, System.Text.RegularExpressions.RegexOptions.None,
                        TimeSpan.FromMilliseconds(PatternTimeoutMs)))
                    {
                        issue = $"{path} 不匹配约定格式：{expression}";
                    }
                }
                catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
                {
                    issue = $"{path} 约定格式正则求值超时：{expression}";
                }
                if (issue is not null)
                {
                    yield return new JobParameterValidationIssue(path, issue);
                }
            }
        }

        if (value.ValueKind is JsonValueKind.Number)
        {
            var number = value.GetDouble();
            if (rule.TryGetProperty("minimum", out var minimum)
                && minimum.ValueKind == JsonValueKind.Number
                && number < minimum.GetDouble())
            {
                yield return new JobParameterValidationIssue(path, $"{path} 不能小于 {minimum}");
            }

            if (rule.TryGetProperty("maximum", out var maximum)
                && maximum.ValueKind == JsonValueKind.Number
                && number > maximum.GetDouble())
            {
                yield return new JobParameterValidationIssue(path, $"{path} 不能大于 {maximum}");
            }
        }

        if (rule.TryGetProperty("enum", out var enumElement) && enumElement.ValueKind == JsonValueKind.Array)
        {
            var allowed = enumElement.EnumerateArray().Select(item => item.ToString()).ToList();
            if (!allowed.Contains(value.ToString(), StringComparer.Ordinal))
            {
                yield return new JobParameterValidationIssue(path,
                    $"{path} 只允许取值为 {string.Join(" / ", allowed)}");
            }
        }
    }

    private static bool MatchesType(string? expected, JsonElement value) => expected switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "string" => value.ValueKind == JsonValueKind.String,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        "number" => value.ValueKind == JsonValueKind.Number,
        _ => true
    };
}
