using System.IO.Compression;
using System.Text;
using System.Text.Json;

using MudAdmin.Application.System;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.UnitTests.Ai.Governance;

/// <summary>技能 ZIP 安全校验口径（大小/条目/白名单/路径/frontmatter/正文）与重建、资源预览。</summary>
public sealed class AiSkillZipValidatorTests
{
    private const string SkillMd =
        "---\nname: data-report\ndescription: 数据报表技能，用于按模板生成报表\n---\n# 报表技能\n正文内容";

    private static AiSkillOptions Options(Action<AiSkillOptions>? configure = null)
    {
        var options = new AiSkillOptions();
        configure?.Invoke(options);
        return options;
    }

    private static byte[] Zip(params (string Path, string Content)[] files)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in files)
            {
                var entry = archive.CreateEntry(path);
                using var stream = entry.Open();
                var bytes = Encoding.UTF8.GetBytes(content);
                stream.Write(bytes, 0, bytes.Length);
            }
        }
        return memory.ToArray();
    }

    private static Task<(AiSkillUploadModel Model, byte[] ZipBytes)> ValidateAsync(
        byte[] zip, AiSkillOptions? options = null)
        => AiSkillZipValidator.ValidateAsync(new MemoryStream(zip, writable: false), zip.LongLength,
            options ?? Options());

    [Fact]
    public async Task 合法ZIP解析出名称描述正文与资源清单()
    {
        var zip = Zip(("SKILL.md", SkillMd), ("assets/template.csv", "日期,金额\n2026-01-01,1"));

        var (model, bytes) = await ValidateAsync(zip);

        Assert.Equal("data-report", model.Name);
        Assert.Contains("数据报表技能", model.Description, StringComparison.Ordinal);
        Assert.StartsWith("# 报表技能", model.SkillMd, StringComparison.Ordinal);
        Assert.NotNull(model.ResourceManifestJson);
        using var manifest = JsonDocument.Parse(model.ResourceManifestJson!);
        var entry = manifest.RootElement.EnumerateArray().Single();
        Assert.Equal("assets/template.csv", entry.GetProperty("path").GetString());
        Assert.True(entry.GetProperty("bytes").GetInt64() > 0);
        Assert.Contains("日期,金额", entry.GetProperty("summary").GetString(), StringComparison.Ordinal);
        Assert.Equal(zip, bytes);
    }

    // 「功能未启用拒绝上传」属于命令层职责，
    // 由 SysAiSkillCommandTests 覆盖；校验器只负责 ZIP 结构安全。

    [Fact]
    public async Task 空包或缺SKILL_md或重复SKILL_md均拒绝()
    {
        await Assert.ThrowsAsync<ServiceException>(() => ValidateAsync(Zip()));
        await Assert.ThrowsAsync<ServiceException>(() => ValidateAsync(Zip(("a.txt", "x"))));
        await Assert.ThrowsAsync<ServiceException>(() =>
            ValidateAsync(Zip(("SKILL.md", SkillMd), ("sub/SKILL.md", SkillMd))));
    }

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("/absolute/path.txt")]
    [InlineData("C:/windows/system32/evil.txt")]
    [InlineData("assets/../../escape.md")]
    [InlineData("folder\\..\\..\\escape.md")]
    public async Task 非法路径一律拒绝(string path)
    {
        var zip = Zip(("SKILL.md", SkillMd), (path, "内容"));

        var exception = await Assert.ThrowsAsync<ServiceException>(() => ValidateAsync(zip));

        Assert.Contains("非法路径", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 扩展名白名单拦截可执行文件()
    {
        var zip = Zip(("SKILL.md", SkillMd), ("run.ps1", "Get-Process"));

        var exception = await Assert.ThrowsAsync<ServiceException>(() => ValidateAsync(zip));

        Assert.Contains("不允许的文件类型", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 单文件超限时拒绝()
    {
        var options = Options(value => value.MaxEntryBytes = 10);
        var zip = Zip(("SKILL.md", SkillMd), ("big.txt", new string('x', 4096)));

        var exception = await Assert.ThrowsAsync<ServiceException>(() => ValidateAsync(zip, options));

        Assert.Contains("超过单文件上限", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 条目数超限与总大小超限均拒绝()
    {
        var manyFiles = Enumerable.Range(0, 6).Select(i => ($"f{i}.txt", "x")).ToArray();
        var entriesException = await Assert.ThrowsAsync<ServiceException>(() =>
            ValidateAsync(Zip(manyFiles.Prepend(("SKILL.md", SkillMd)).ToArray()),
                Options(value => value.MaxEntries = 5)));
        Assert.Contains("条目数超过上限", entriesException.Message, StringComparison.Ordinal);

        var sizeException = await Assert.ThrowsAsync<ServiceException>(() =>
            ValidateAsync(Zip(("SKILL.md", SkillMd)), Options(value => value.MaxPackageBytes = 16)));
        Assert.Contains("大小超过上限", sizeException.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 累计解压字节超过上限时拒绝()
    {
        var options = Options(value => value.MaxTotalUncompressedBytes = 10);
        var zip = Zip(("SKILL.md", SkillMd), ("assets/big.csv", new string('x', 1024)));

        var exception = await Assert.ThrowsAsync<ServiceException>(() => ValidateAsync(zip, options));

        Assert.Contains("解压后总大小超过上限", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task frontmatter缺字段或缺结束分隔线均拒绝()
    {
        var noDescription = await Assert.ThrowsAsync<ServiceException>(() =>
            ValidateAsync(Zip(("SKILL.md", "---\nname: x\n---\n正文"))));
        Assert.Contains("缺少 description", noDescription.Message, StringComparison.Ordinal);

        var noName = await Assert.ThrowsAsync<ServiceException>(() =>
            ValidateAsync(Zip(("SKILL.md", "---\ndescription: x\n---\n正文"))));
        Assert.Contains("缺少 name", noName.Message, StringComparison.Ordinal);

        var unclosed = await Assert.ThrowsAsync<ServiceException>(() =>
            ValidateAsync(Zip(("SKILL.md", "---\nname: x\ndescription: y\n正文"))));
        Assert.Contains("缺少结束分隔线", unclosed.Message, StringComparison.Ordinal);

        var noFrontmatter = await Assert.ThrowsAsync<ServiceException>(() =>
            ValidateAsync(Zip(("SKILL.md", "# 直接正文"))));
        Assert.Contains("frontmatter", noFrontmatter.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 超长正文与非UTF8字节拒绝()
    {
        var longBody = new string('字', SysAiSkillVersion.MaxSkillMdChars + 1);
        var longException = await Assert.ThrowsAsync<ServiceException>(() =>
            ValidateAsync(Zip(("SKILL.md", $"---\nname: long\ndescription: d\n---\n{longBody}"))));
        Assert.Contains("正文不能超过", longException.Message, StringComparison.Ordinal);

        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            var skill = archive.CreateEntry("SKILL.md");
            using (var stream = skill.Open())
            {
                var bytes = Encoding.UTF8.GetBytes(SkillMd);
                stream.Write(bytes, 0, bytes.Length);
            }
            var bad = archive.CreateEntry("bad.txt");
            using var badStream = bad.Open();
            badStream.Write(new byte[] { 0xFF, 0xFE, 0x00 }, 0, 3);
        }
        var invalidUtf8 = memory.ToArray();
        var utf8Exception = await Assert.ThrowsAsync<ServiceException>(() => ValidateAsync(invalidUtf8));
        Assert.Contains("UTF-8", utf8Exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 单一包裹目录的ZIP剥离外层后通过()
    {
        var zip = Zip(
            ("essential-skills-package/SKILL.md", SkillMd),
            ("essential-skills-package/assets/template.csv", "日期,金额\n2026-01-01,1"));

        var (model, bytes) = await ValidateAsync(zip);

        Assert.Equal("data-report", model.Name);
        Assert.Contains("数据报表技能", model.Description, StringComparison.Ordinal);
        Assert.NotNull(model.ResourceManifestJson);
        using var manifest = JsonDocument.Parse(model.ResourceManifestJson!);
        var paths = manifest.RootElement.EnumerateArray()
            .Select(entry => entry.GetProperty("path").GetString()!)
            .ToArray();
        Assert.Equal(["assets/template.csv"], paths);
        Assert.Equal(zip, bytes);
    }

    [Fact]
    public async Task 包裹目录内缺SKILL_md或多顶层目录混合仍拒绝()
    {
        var noSkill = await Assert.ThrowsAsync<ServiceException>(() =>
            ValidateAsync(Zip(("essential-skills-package/_meta.json", "{}"))));
        Assert.Contains("缺少 SKILL.md", noSkill.Message, StringComparison.Ordinal);

        var mixedRoots = await Assert.ThrowsAsync<ServiceException>(() =>
            ValidateAsync(Zip(("pkg/SKILL.md", SkillMd), ("other/data.txt", "x"))));
        Assert.Contains("缺少 SKILL.md", mixedRoots.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 路径归一化统一反斜杠并保留相对层级()
    {
        Assert.Equal("assets/example.md", AiSkillZipValidator.NormalizeEntryPath("assets\\example.md"));
        Assert.Equal("a/b/c.md", AiSkillZipValidator.NormalizeEntryPath("./a/b/c.md"));
        Assert.Throws<ServiceException>(() => AiSkillZipValidator.NormalizeEntryPath("a//b/../c.md"));
    }

    [Fact]
    public async Task 重建ZIP保留资源条目并写入新的描述与正文()
    {
        var sourceZip = Zip(("SKILL.md", SkillMd), ("assets/template.csv", "日期,金额\n2026-01-01,1"));

        var rebuiltBytes = AiSkillZipValidator.RebuildZip(sourceZip, "data-report", "新描述", "新的正文内容",
            Options());
        var (model, _) = await ValidateAsync(rebuiltBytes);

        Assert.Equal("data-report", model.Name);
        Assert.Equal("新描述", model.Description);
        Assert.Equal("新的正文内容", model.SkillMd);
        var resource = Assert.Single(JsonSerializer.Deserialize<List<AiSkillResourceEntry>>(
            model.ResourceManifestJson!, MudAdmin.SharedKernel.Serialization.JsonDefaults.Storage)!);
        Assert.Equal("assets/template.csv", resource.Path);
    }

    [Fact]
    public async Task 重建ZIP写入完整frontmatter元数据且空元数据只写名称描述()
    {
        var sourceZip = Zip(("SKILL.md", SkillMd), ("assets/template.csv", "日期,金额\n2026-01-01,1"));
        var metadata = new AiSkillMetadata
        {
            Version = "1.0.0",
            Tags = ["报表"],
            Intents = ["生成报告"],
            Priority = 5,
            BoundTools = ["business:query_contract"],
            RequiredPermissions = ["document:document:upload"],
            McpServerIds = ["1"],
            Variables = ["user_name"]
        };

        var rebuiltBytes = AiSkillZipValidator.RebuildZip(sourceZip, "data-report", "新描述", "新的正文内容",
            Options(), metadata);
        var (rebuilt, _) = await ValidateAsync(rebuiltBytes);

        Assert.Equal("1.0.0", rebuilt.Metadata.Version);
        Assert.Equal(["报表"], rebuilt.Metadata.Tags);
        Assert.Equal(["生成报告"], rebuilt.Metadata.Intents);
        Assert.Equal(5, rebuilt.Metadata.Priority);
        Assert.Equal(["business:query_contract"], rebuilt.Metadata.BoundTools);
        Assert.Equal(["document:document:upload"], rebuilt.Metadata.RequiredPermissions);
        Assert.Equal(["1"], rebuilt.Metadata.McpServerIds);
        Assert.Equal(["user_name"], rebuilt.Metadata.Variables);

        var withoutMetadata = AiSkillZipValidator.RebuildZip(sourceZip, "data-report", "新描述", "新的正文内容",
            Options());
        var (plain, _) = await ValidateAsync(withoutMetadata);
        Assert.True(plain.Metadata.IsEmpty);
        Assert.DoesNotContain("version:", plain.SkillMd, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 重建ZIP对含引号与反斜杠的描述标签往返不损坏()
    {
        var sourceZip = Zip(("SKILL.md", SkillMd));
        const string description = "报表技能，支持 \"双引号\" 与 \\ 反斜杠";
        var metadata = new AiSkillMetadata
        {
            Tags = ["a, \"b\""],
            Intents = ["C:\\路径"],
            BoundTools = ["business:query_contract"]
        };

        var rebuiltBytes = AiSkillZipValidator.RebuildZip(sourceZip, "data-report", description, "正文",
            Options(), metadata);
        var (rebuilt, _) = await ValidateAsync(rebuiltBytes);

        Assert.Equal(description, rebuilt.Description);
        Assert.Equal(["a, \"b\""], rebuilt.Metadata.Tags);
        Assert.Equal(["C:\\路径"], rebuilt.Metadata.Intents);
        Assert.Equal(["business:query_contract"], rebuilt.Metadata.BoundTools);
    }

    [Fact]
    public void 读取单个文本资源支持包裹目录并拦截非法路径与不支持类型()
    {
        var zip = Zip(("pkg/SKILL.md", SkillMd), ("pkg/assets/template.csv", "a,b\n1,2"));
        var options = Options();

        var resource = AiSkillZipValidator.ReadTextResource(zip, "assets/template.csv", options);
        Assert.Equal("assets/template.csv", resource.Path);
        Assert.Contains("a,b", resource.Content, StringComparison.Ordinal);

        Assert.Throws<ServiceException>(() =>
            AiSkillZipValidator.ReadTextResource(zip, "SKILL.md", options));
        Assert.Throws<ServiceException>(() =>
            AiSkillZipValidator.ReadTextResource(zip, "../escape.csv", options));
        Assert.Throws<ServiceException>(() =>
            AiSkillZipValidator.ReadTextResource(zip, "missing.csv", options));
    }
}
