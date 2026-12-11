using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Application.System;

/// <summary>ZIP 校验通过后的技能包模型（正文与资源清单，ZIP 字节另行交给 OSS）。</summary>
public sealed record AiSkillPackageUploadModel(
    string Name,
    string Description,
    string SkillMd,
    string? ResourceManifestJson);

/// <summary>
/// 技能包 ZIP 安全校验的唯一口径（PRD-23 §3.5）：
/// <list type="bullet">
/// <item>总大小 ≤ <c>Ai:Skill:MaxPackageBytes</c>，条目数 ≤ <c>MaxEntries</c>，单文件 ≤ <c>MaxEntryBytes</c>；</item>
/// <item>扩展名白名单（默认 .md/.txt/.json/.csv/.yaml）；</item>
/// <item>路径穿越 / 绝对路径 / 盘符一律拒绝；</item>
/// <item>SKILL.md 必填（位于 ZIP 根目录，或全部条目同属的唯一顶层目录下），frontmatter 必须含 name 与 description；正文 ≤ 20k（领域层同口径）。</item>
/// </list>
/// 只解释为「提示词指令包 + 只读资源引用」，不支持任意脚本执行。
/// </summary>
public static class AiSkillZipValidator
{
    private const int MaxSummaryChars = 200;

    private static readonly Regex DrivePattern = new("^[A-Za-z]:", RegexOptions.Compiled);
    private static readonly Regex FrontmatterDelimiter = new("^-{3,}\\s*$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions ManifestJsonOptions = JsonDefaults.Storage;

    /// <summary>校验并解析 ZIP；失败抛 <see cref="ServiceException"/>（可读中文诊断）。
    /// 功能开关由命令层统一裁决（<see cref="SysAiSkillPackageHandlers.EnsureFeatureEnabled"/>）。</summary>
    public static async Task<(AiSkillPackageUploadModel Model, byte[] ZipBytes)> ValidateAsync(
        Stream zipStream, long length, AiSkillOptions options, CancellationToken ct = default)
    {
        if (length <= 0)
        {
            throw new ServiceException("技能包 ZIP 不能为空");
        }
        if (options.MaxPackageBytes > 0 && length > options.MaxPackageBytes)
        {
            throw new ServiceException(
                $"技能包 ZIP 大小超过上限 {options.MaxPackageBytes / 1024d / 1024d:0.#}MB");
        }

        var zipBytes = await ReadAllAsync(zipStream, length, options.MaxPackageBytes, ct);
        using var archive = new ZipArchive(new MemoryStream(zipBytes, writable: false), ZipArchiveMode.Read);
        var entries = archive.Entries.Where(entry => !string.IsNullOrEmpty(entry.Name)).ToArray();
        if (entries.Length == 0)
        {
            throw new ServiceException("技能包 ZIP 内没有可用文件");
        }
        if (options.MaxEntries > 0 && entries.Length > options.MaxEntries)
        {
            throw new ServiceException($"技能包条目数超过上限 {options.MaxEntries}");
        }

        // 先归一化全部路径（非法路径在此拒绝），再识别「单一包裹目录」：
        // 所有条目同属一个顶层目录时自动剥离该层，兼容直接压缩文件夹得到的 ZIP。
        var paths = new string[entries.Length];
        for (var i = 0; i < entries.Length; i++)
        {
            paths[i] = NormalizeEntryPath(entries[i].FullName);
        }
        var wrapperPrefix = ResolveWrapperPrefix(paths);

        var allowed = options.AllowedExtensions.Select(extension => extension.ToLowerInvariant()).ToHashSet();
        var resources = new List<AiSkillResourceEntry>();
        string? skillContent = null;
        long totalUncompressed = 0;
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            var path = StripPrefix(paths[i], wrapperPrefix);
            if (allowed.Count > 0 && !allowed.Contains(Path.GetExtension(path).ToLowerInvariant()))
            {
                throw new ServiceException($"技能包含不允许的文件类型：{path}");
            }

            var bytes = await ReadEntryAsync(entry, options.MaxEntryBytes, ct);
            // 累积解压字节上限：逐条目 500KB × 50 会放过 ZIP 炸弹，累计口径按解压总量兜底
            totalUncompressed += bytes.LongLength;
            if (options.MaxTotalUncompressedBytes > 0 && totalUncompressed > options.MaxTotalUncompressedBytes)
            {
                throw new ServiceException(
                    $"技能包解压后总大小超过上限 {options.MaxTotalUncompressedBytes / 1024d / 1024d:0.#}MB");
            }
            var text = DecodeUtf8(bytes);
            if (string.Equals(path, SysAiSkillPackage.SkillFileName, StringComparison.OrdinalIgnoreCase))
            {
                if (skillContent is not null)
                {
                    throw new ServiceException("技能包包含多个 SKILL.md");
                }
                skillContent = text;
                continue;
            }

            resources.Add(new AiSkillResourceEntry(path, bytes.LongLength, Summarize(text)));
        }

        if (skillContent is null)
        {
            throw new ServiceException("技能包缺少 SKILL.md（需放在 ZIP 根目录或唯一的顶层目录下）");
        }

        var (name, description, body) = ParseSkillMd(skillContent);
        if (body.Length > SysAiSkillPackage.MaxSkillMdChars)
        {
            throw new ServiceException($"SKILL.md 正文不能超过 {SysAiSkillPackage.MaxSkillMdChars} 个字符");
        }
        if (description.Length > SysAiSkillPackage.MaxDescriptionLength)
        {
            throw new ServiceException($"技能描述不能超过 {SysAiSkillPackage.MaxDescriptionLength} 个字符");
        }

        string? manifest = null;
        if (resources.Count > 0)
        {
            if (resources.Count > SysAiSkillPackage.MaxResourceEntryCount)
            {
                throw new ServiceException($"技能资源清单最多 {SysAiSkillPackage.MaxResourceEntryCount} 项");
            }
            manifest = JsonSerializer.Serialize(resources, ManifestJsonOptions);
            if (manifest.Length > SysAiSkillPackage.MaxResourceManifestChars)
            {
                throw new ServiceException($"技能资源清单不能超过 {SysAiSkillPackage.MaxResourceManifestChars} 个字符");
            }
        }

        return (new AiSkillPackageUploadModel(name, description, body, manifest), zipBytes);
    }

    /// <summary>
    /// 识别单一包裹目录：所有条目都位于同一个顶层目录下时返回该目录前缀（含末尾 /），否则返回 null。
    /// 用于兼容「直接压缩文件夹」产生的 ZIP；平铺包与多顶层目录混合的包不受影响。
    /// </summary>
    private static string? ResolveWrapperPrefix(string[] paths)
    {
        if (paths.Length == 0)
        {
            return null;
        }

        string? prefix = null;
        foreach (var path in paths)
        {
            var separator = path.IndexOf('/');
            if (separator <= 0)
            {
                return null;
            }
            var segment = path[..separator];
            prefix ??= segment;
            if (!string.Equals(segment, prefix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }
        return prefix + "/";
    }

    /// <summary>剥离包裹目录前缀（大小写不敏感匹配，保留余下路径原貌）。</summary>
    private static string StripPrefix(string path, string? prefix)
    {
        if (prefix is null || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }
        return path[prefix.Length..];
    }

    /// <summary>
    /// 归一化条目路径并拦截穿越/绝对路径/盘符：统一反斜杠后按段检查。
    /// </summary>
    public static string NormalizeEntryPath(string fullName)
    {
        var normalized = fullName.Replace('\\', '/');
        if (normalized.StartsWith('/')
            || DrivePattern.IsMatch(normalized)
            || Path.IsPathRooted(fullName))
        {
            throw new ServiceException($"技能包含非法路径：{fullName}");
        }
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(segment => !string.Equals(segment, ".", StringComparison.Ordinal)).ToArray();
        if (segments.Any(segment => string.Equals(segment, "..", StringComparison.Ordinal)))
        {
            throw new ServiceException($"技能包含非法路径：{fullName}");
        }
        return string.Join('/', segments);
    }

    /// <summary>解析 SKILL.md：要求 frontmatter 含 name/description，返回去掉 frontmatter 的正文。</summary>
    public static (string Name, string Description, string Body) ParseSkillMd(string content)
    {
        var lines = content.Split('\n');
        if (lines.Length == 0 || !FrontmatterDelimiter.IsMatch(lines[0].TrimEnd('\r')))
        {
            throw new ServiceException("SKILL.md 必须以 frontmatter（---）开头并声明 name 与 description");
        }

        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var end = -1;
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (FrontmatterDelimiter.IsMatch(line))
            {
                end = i;
                break;
            }
            var separator = line.IndexOf(':');
            if (separator <= 0)
            {
                continue;
            }
            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim().Trim('"', '\'');
            if (key.Length > 0 && value.Length > 0)
            {
                meta[key] = value;
            }
        }
        if (end < 0)
        {
            throw new ServiceException("SKILL.md frontmatter 缺少结束分隔线（---）");
        }
        if (!meta.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name))
        {
            throw new ServiceException("SKILL.md frontmatter 缺少 name");
        }
        if (!meta.TryGetValue("description", out var description) || string.IsNullOrWhiteSpace(description))
        {
            throw new ServiceException("SKILL.md frontmatter 缺少 description");
        }

        var body = string.Join('\n', lines[(end + 1)..]).TrimStart('\r', '\n');
        if (body.Length == 0)
        {
            throw new ServiceException("SKILL.md 正文不能为空");
        }

        try
        {
            // 名称合法性由领域层单一裁决，这里提前失败给出可读诊断；
            // 指纹 / 字节数为版本行创建参数，此处置占位值，不参与诊断结论。
            _ = SysAiSkillPackage.Create(name, 1, description, body, null, 0,
                new string('0', SysAiSkillPackage.MaxSha256Length), 1, null);
        }
        catch (DomainException ex)
        {
            throw new ServiceException(ex.Message);
        }
        return (name.Trim(), description.Trim(), body);
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, long length, int maxBytes,
        CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var quota = maxBytes > 0 ? maxBytes : int.MaxValue;
        await stream.CopyToAsync(buffer, quota + 1, ct);
        if (buffer.Length > quota)
        {
            throw new ServiceException("技能包 ZIP 大小超过上限");
        }
        return buffer.ToArray();
    }

    private static async Task<byte[]> ReadEntryAsync(ZipArchiveEntry entry, int maxBytes, CancellationToken ct)
    {
        using var output = new MemoryStream();
        await using var input = entry.Open();
        if (maxBytes > 0)
        {
            var buffer = new byte[81920];
            long total = 0;
            while (true)
            {
                var read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
                if (read == 0)
                {
                    break;
                }
                total += read;
                if (total > maxBytes)
                {
                    throw new ServiceException($"技能包文件「{entry.FullName}」超过单文件上限 {maxBytes / 1024}KB");
                }
                output.Write(buffer, 0, read);
            }
        }
        else
        {
            await input.CopyToAsync(output, ct);
        }
        return output.ToArray();
    }

    private static string DecodeUtf8(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new ServiceException("技能包文件必须是 UTF-8 文本");
        }
    }

    private static string? Summarize(string text)
    {
        var firstLine = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();
        if (string.IsNullOrWhiteSpace(firstLine))
        {
            return null;
        }
        return firstLine.Length <= MaxSummaryChars ? firstLine : firstLine[..MaxSummaryChars] + "…";
    }
}
