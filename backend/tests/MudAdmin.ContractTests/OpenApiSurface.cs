using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MudAdmin.ContractTests;

/// <summary>
/// OpenAPI 契约面提取 / 归一化 / 基线 diff（对应 docs/需求说明-01-系统基础设施.md 结构层门禁）：
/// 只提取「对外可见且不可回退」的要素——端点（方法+路径）、参数名、请求体媒体类型、响应码、模型属性与类型；
/// 规则是「允许新增、禁止变更/缺失」（与迁移方案 §6.5 一致）。
/// 归一化后按字母序输出，保证基线文件稳定、diff 可读。
/// </summary>
public static class OpenApiSurface
{
    /// <summary>基线与黄金报文所在目录（以源码文件定位，避免受输出目录影响）</summary>
    public static string BaselineDirectory([CallerFilePath] string sourceFile = "")
        => Path.Combine(Path.GetDirectoryName(sourceFile)!, "Baselines");

    /// <summary>读取基线（不存在返回 null）</summary>
    public static JsonNode? TryReadBaseline(string fileName)
    {
        var path = Path.Combine(BaselineDirectory(), fileName);
        return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) : null;
    }

    /// <summary>写入基线（人工审查后提交）</summary>
    public static void WriteBaseline(string fileName, JsonNode content)
    {
        var dir = BaselineDirectory();
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, fileName), Serialize(content));
    }

    public static string Serialize(JsonNode node) => node.ToJsonString(new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    /// <summary>是否处于「更新基线」模式（MUDADMIN_CONTRACT_UPDATE=1）</summary>
    public static bool UpdateMode
        => Environment.GetEnvironmentVariable("MUDADMIN_CONTRACT_UPDATE") == "1";

    // —— 提取 ——

    /// <summary>把 OpenAPI 文档压成可比较的契约面</summary>
    public static JsonObject Extract(JsonNode document)
    {
        var operations = new JsonObject();
        var paths = document["paths"] as JsonObject ?? new JsonObject();

        foreach (var (path, pathItem) in paths)
        {
            if (pathItem is not JsonObject pathObject)
            {
                continue;
            }

            var pathParameters = ParameterKeys(pathObject["parameters"]);

            foreach (var (method, operation) in pathObject)
            {
                if (operation is not JsonObject op || !IsHttpMethod(method))
                {
                    continue;
                }

                var parameters = new SortedSet<string>(pathParameters, StringComparer.Ordinal);
                parameters.UnionWith(ParameterKeys(op["parameters"]));

                var requestBodies = new SortedSet<string>(StringComparer.Ordinal);
                if (op["requestBody"]?["content"] is JsonObject bodyContent)
                {
                    foreach (var (mediaType, _) in bodyContent)
                    {
                        requestBodies.Add(mediaType);
                    }
                }

                var responses = new SortedSet<string>(StringComparer.Ordinal);
                if (op["responses"] is JsonObject responseObject)
                {
                    foreach (var (status, _) in responseObject)
                    {
                        responses.Add(status);
                    }
                }

                operations[$"{method.ToUpperInvariant()} {path}"] = new JsonObject
                {
                    ["parameters"] = ToArray(parameters),
                    ["requestBodies"] = ToArray(requestBodies),
                    ["responses"] = ToArray(responses),
                };
            }
        }

        var schemas = new JsonObject();
        if (document["components"]?["schemas"] is JsonObject schemaObject)
        {
            foreach (var (name, schema) in schemaObject)
            {
                var properties = new JsonObject();
                if (schema?["properties"] is JsonObject props)
                {
                    foreach (var (property, propertySchema) in props)
                    {
                        properties[property] = DescribeType(propertySchema);
                    }
                }
                schemas[name] = properties;
            }
        }

        return new JsonObject
        {
            ["operations"] = Sorted(operations),
            ["schemas"] = Sorted(schemas),
        };
    }

    private static JsonArray ToArray(IEnumerable<string> values)
    {
        var array = new JsonArray();
        foreach (var value in values)
        {
            array.Add(value);
        }
        return array;
    }

    private static JsonObject Sorted(JsonObject source)
    {
        var result = new JsonObject();
        foreach (var key in source.Select(pair => pair.Key).OrderBy(k => k, StringComparer.Ordinal))
        {
            result[key] = source[key]?.DeepClone();
        }
        return result;
    }

    private static bool IsHttpMethod(string name)
        => name is "get" or "post" or "put" or "delete" or "patch" or "head" or "options" or "trace";

    private static IEnumerable<string> ParameterKeys(JsonNode? parameters)
    {
        if (parameters is not JsonArray array)
        {
            yield break;
        }

        foreach (var parameter in array)
        {
            var name = parameter?["name"]?.GetValue<string>();
            var location = parameter?["in"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(location))
            {
                yield return $"{location}:{name}";
            }
        }
    }

    /// <summary>类型签名：$ref / type(format) / array&lt;item&gt; / nullable 后缀</summary>
    private static string DescribeType(JsonNode? schema)
        => schema is JsonObject obj ? DescribeCore(obj) : "any";

    private static string DescribeCore(JsonObject schema)
    {
        if (Text(schema["$ref"]) is { } reference)
        {
            return "$ref:" + reference.Split('/').Last();
        }

        foreach (var combinator in new[] { "oneOf", "anyOf", "allOf" })
        {
            if (schema[combinator] is JsonArray variants)
            {
                return $"{combinator}({string.Join("|", variants.Select(DescribeType).OrderBy(v => v, StringComparer.Ordinal))})";
            }
        }

        // JSON Schema 3.1：nullable 用 type: ["string","null"] 表达（也可能保留 3.0 的 nullable:true）
        if (schema["type"] is JsonArray typeArray)
        {
            var names = typeArray.Select(Text).Where(n => n is not null).ToArray()!;
            var nullable = names.Any(n => n == "null");
            var concrete = names.Where(n => n != "null").ToArray();
            var signature = concrete.Length switch
            {
                0 => "null",
                1 => DescribePlain(concrete[0]!, schema),
                _ => "union(" + string.Join("|", concrete.OrderBy(n => n, StringComparer.Ordinal)) + ")",
            };
            return nullable ? signature + "?" : signature;
        }

        var result = DescribePlain(Text(schema["type"]), schema);
        return BoolValue(schema["nullable"]) == true ? result + "?" : result;
    }

    private static string DescribePlain(string? type, JsonObject schema)
    {
        if (type == "array")
        {
            return $"array<{DescribeType(schema["items"])}>";
        }

        if (type is null)
        {
            return schema["enum"] is JsonArray enumValues
                ? "enum(" + string.Join("|", enumValues.Select(v => v?.ToJsonString() ?? "null")) + ")"
                : "any";
        }

        var format = Text(schema["format"]);
        return string.IsNullOrEmpty(format) ? type : $"{type}({format})";
    }

    /// <summary>安全取字符串（节点可能是数组/对象，直接 GetValue&lt;string&gt; 会抛）</summary>
    private static string? Text(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool? BoolValue(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

    // —— diff ——

    /// <summary>
    /// 比较基线（旧）与当前（新）：返回违规项；允许新增端点/参数/响应码/模型/属性。
    /// </summary>
    public static IReadOnlyList<string> Diff(JsonNode baseline, JsonNode current)
    {
        var violations = new List<string>();
        var baselineOps = baseline["operations"] as JsonObject ?? new JsonObject();
        var currentOps = current["operations"] as JsonObject ?? new JsonObject();

        foreach (var (id, baseOp) in baselineOps)
        {
            if (currentOps[id] is not JsonObject nowOp)
            {
                violations.Add($"缺失端点：{id}");
                continue;
            }

            foreach (var bucket in new[] { "parameters", "requestBodies", "responses" })
            {
                var expected = Strings(baseOp?[bucket]);
                var actual = Strings(nowOp[bucket]);
                foreach (var item in expected.Where(e => !actual.Contains(e)))
                {
                    violations.Add($"端点 {id} 缺失 {bucket} 项：{item}");
                }
            }
        }

        var baselineSchemas = baseline["schemas"] as JsonObject ?? new JsonObject();
        var currentSchemas = current["schemas"] as JsonObject ?? new JsonObject();
        foreach (var (name, baseProps) in baselineSchemas)
        {
            if (currentSchemas[name] is not JsonObject nowProps)
            {
                violations.Add($"缺失模型：{name}");
                continue;
            }

            if (baseProps is not JsonObject baseProperties)
            {
                continue;
            }

            foreach (var (property, baseType) in baseProperties)
            {
                var actualType = nowProps[property]?.GetValue<string>();
                if (actualType is null)
                {
                    violations.Add($"模型 {name} 缺失属性：{property}");
                }
                else if (!string.Equals(actualType, baseType?.GetValue<string>(), StringComparison.Ordinal))
                {
                    violations.Add($"模型 {name}.{property} 类型变更：{baseType} → {actualType}");
                }
            }
        }

        return violations;
    }

    private static HashSet<string> Strings(JsonNode? node)
        => node is JsonArray array
            ? array.Select(item => item?.GetValue<string>() ?? string.Empty).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
}
