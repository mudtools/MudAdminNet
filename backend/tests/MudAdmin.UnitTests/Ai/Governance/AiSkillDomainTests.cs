using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.UnitTests.Ai.Governance;

/// <summary>技能资产与版本快照的领域不变量：名称、状态、来源与文本上限。</summary>
public sealed class AiSkillDomainTests
{
    [Fact]
    public void 技能名去除首尾空白并校验格式与长度()
    {
        Assert.Equal("data-report", SysAiSkill.NormalizeName("  data-report  "));
        Assert.Equal("a.b_c-1", SysAiSkill.NormalizeName("a.b_c-1"));
        Assert.Equal(SysAiSkill.MaxNameLength, SysAiSkill.NormalizeName(new string('a', SysAiSkill.MaxNameLength)).Length);

        Assert.Throws<DomainException>(() => SysAiSkill.NormalizeName(null));
        Assert.Throws<DomainException>(() => SysAiSkill.NormalizeName("   "));
        Assert.Throws<DomainException>(() => SysAiSkill.NormalizeName("-leading"));
        Assert.Throws<DomainException>(() => SysAiSkill.NormalizeName("has space"));
        Assert.Throws<DomainException>(() => SysAiSkill.NormalizeName("中文名"));
        Assert.Throws<DomainException>(() => SysAiSkill.NormalizeName(new string('a', SysAiSkill.MaxNameLength + 1)));
    }

    [Fact]
    public void 技能创建默认启用且启停与软删除可切换()
    {
        var skill = SysAiSkill.Create(" data-report ");
        var deletedAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

        Assert.Equal("data-report", skill.Name);
        Assert.Equal(SystemConstants.Normal, skill.Status);
        Assert.True(skill.IsEnabled);
        Assert.Equal("0", skill.DelFlag);

        skill.Disable();
        Assert.Equal(SystemConstants.Disable, skill.Status);
        Assert.False(skill.IsEnabled);
        skill.Enable();
        Assert.True(skill.IsEnabled);

        skill.SoftDelete(deletedAt);
        Assert.Equal("1", skill.DelFlag);
        Assert.Equal(deletedAt, skill.DeleteTime);
    }

    [Fact]
    public void 版本创建校验归属版本号描述正文指纹字节数与来源()
    {
        var sha = new string('a', SysAiSkillVersion.MaxSha256Length);
        var version = SysAiSkillVersion.Create(1, 2, " 描述 ", "正文", null, 9, sha, 10, " 首次上传 ", "Upload");

        Assert.Equal(1, version.SkillId);
        Assert.Equal(2, version.VersionNo);
        Assert.Equal("描述", version.Description);
        Assert.Equal("正文", version.SkillMd);
        Assert.Null(version.ResourceManifestJson);
        Assert.Equal("首次上传", version.Remark);
        Assert.Equal(AiSkillVersionSources.Upload, version.Source);
        Assert.Equal("0", version.DelFlag);

        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(0, 1, "d", "m", null, 1, sha, 1, null, AiSkillVersionSources.Upload));
        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(1, 0, "d", "m", null, 1, sha, 1, null, AiSkillVersionSources.Upload));
        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(1, 1, " ", "m", null, 1, sha, 1, null, AiSkillVersionSources.Upload));
        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(1, 1, new string('d', SysAiSkillVersion.MaxDescriptionLength + 1),
                "m", null, 1, sha, 1, null, AiSkillVersionSources.Upload));
        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(1, 1, "d", " ", null, 1, sha, 1, null, AiSkillVersionSources.Upload));
        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(1, 1, "d", new string('m', SysAiSkillVersion.MaxSkillMdChars + 1),
                null, 1, sha, 1, null, AiSkillVersionSources.Upload));
        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(1, 1, "d", "m", new string('x', SysAiSkillVersion.MaxResourceManifestChars + 1),
                1, sha, 1, null, AiSkillVersionSources.Upload));
        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(1, 1, "d", "m", null, 1, "short", 1, null, AiSkillVersionSources.Upload));
        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(1, 1, "d", "m", null, 1, sha, 0, null, AiSkillVersionSources.Upload));
        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(1, 1, "d", "m", null, 1, sha, 1, null, "Unknown"));
        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(1, 1, "d", "m", null, 1, sha, 1,
                new string('r', SysAiSkillVersion.MaxRemarkLength + 1), AiSkillVersionSources.Upload));
    }

    [Fact]
    public void 版本来源枚举值与白名单一致()
    {
        Assert.True(AiSkillVersionSources.IsValid(AiSkillVersionSources.Upload));
        Assert.True(AiSkillVersionSources.IsValid(AiSkillVersionSources.Edit));
        Assert.True(AiSkillVersionSources.IsValid(AiSkillVersionSources.Rollback));
        Assert.False(AiSkillVersionSources.IsValid(null));
        Assert.False(AiSkillVersionSources.IsValid("upload"));
        Assert.False(AiSkillVersionSources.IsValid("Delete"));
    }

    [Fact]
    public void 资源清单损坏时解析为空集合()
    {
        var version = SysAiSkillVersion.Create(1, 1, "d", "m", null, 1,
            new string('a', SysAiSkillVersion.MaxSha256Length), 1, null, AiSkillVersionSources.Edit);
        version.ResourceManifestJson = "{bad json";

        Assert.Empty(version.GetResources());
        Assert.Empty(SysAiSkillVersion.Create(1, 1, "d", "m", null, 1,
            new string('a', SysAiSkillVersion.MaxSha256Length), 1, null, AiSkillVersionSources.Upload).GetResources());
    }

    [Fact]
    public void 版本元数据缺省不回归旧包且随快照冻结()
    {
        var sha = new string('a', SysAiSkillVersion.MaxSha256Length);
        var legacy = SysAiSkillVersion.Create(1, 1, "d", "m", null, 1, sha, 1, null,
            AiSkillVersionSources.Upload);
        Assert.Null(legacy.MetadataJson);
        Assert.True(legacy.GetMetadata().IsEmpty);

        var metadata = new AiSkillMetadata
        {
            Version = "1.0.0",
            Tags = ["报表"],
            BoundTools = ["business:dept-tree"]
        };
        var json = metadata.Serialize();
        var version = SysAiSkillVersion.Create(1, 1, "d", "m", null, 1, sha, 1, null,
            AiSkillVersionSources.Upload, json);

        Assert.Equal(json, version.MetadataJson);
        Assert.Equal(metadata.BoundTools, version.GetMetadata().BoundTools);

        // 空白入参按未声明处理，避免把空白字符串冻结进快照
        var blank = SysAiSkillVersion.Create(1, 1, "d", "m", null, 1, sha, 1, null,
            AiSkillVersionSources.Upload, "   ");
        Assert.Null(blank.MetadataJson);
    }

    [Fact]
    public void 版本元数据超长或结构非法拒绝创建()
    {
        var sha = new string('a', SysAiSkillVersion.MaxSha256Length);

        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(1, 1, "d", "m", null, 1, sha, 1, null,
                AiSkillVersionSources.Upload, new string('x', SysAiSkillVersion.MaxMetadataChars + 1)));

        var invalidTags = new AiSkillMetadata
        {
            Tags = Enumerable.Repeat("标签", AiSkillMetadata.MaxTags + 1).ToArray()
        };
        Assert.Throws<DomainException>(() =>
            SysAiSkillVersion.Create(1, 1, "d", "m", null, 1, sha, 1, null,
                AiSkillVersionSources.Upload, invalidTags.Serialize()));
    }
}
