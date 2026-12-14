using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Application.System;

/// <summary>
/// 用户导入
/// 逐行处理并累计成功/失败（不整体回滚，与源端一致）；失败汇总在 <see cref="ExcelImportResult{T}.Analysis"/>。
/// Content 以字节数组承载，避免命令持有不可重放的 Stream。
/// </summary>
public sealed record ImportSysUserCommand(byte[] Content, bool UpdateSupport)
    : ICommand<ExcelImportResult<SysUserImportVo>>;

/// <summary>用户导入 Handler：账号存在则按 updateSupport 决定更新或失败；新用户使用 sys.user.initPassword</summary>
public sealed class ImportSysUserCommandHandler(
    ISysUserRepository repository,
    ISysDeptReader deptReader,
    ISysDeptRepository deptRepository,
    ISysConfigRepository configRepository,
    IDictService dictService,
    IPasswordVerifier passwordVerifier,
    IExcelImporter importer,
    ICurrentUser currentUser,
    IUserSessionManager sessionManager,
    ITranslationCacheInvalidator translationCache)
    : ICommandHandler<ImportSysUserCommand, ExcelImportResult<SysUserImportVo>>
{
    public async ValueTask<ExcelImportResult<SysUserImportVo>> Handle(ImportSysUserCommand command,
        CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(command.Content);
        var parsed = importer.Import<SysUserImportVo>(stream, cancellationToken);

        var initPassword = await SysUserPasswordDefaults.GetInitPasswordAsync(configRepository, cancellationToken);
        var passwordHash = passwordVerifier.Hash(initPassword);

        // Excel 行级错误（必填为空/格式错误/类型不支持）与业务校验失败统一汇总，不再"首错中断"
        var result = new ExcelImportResult<SysUserImportVo> { Total = parsed.Total };
        foreach (var error in parsed.Errors)
        {
            result.FailureNum++;
            result.FailureMessages.Add($"{result.FailureNum}、{error}");
        }

        foreach (var row in parsed.Rows)
        {
            try
            {
                await ImportRowAsync(row, command.UpdateSupport, passwordHash, cancellationToken);
                result.SuccessNum++;
                result.SuccessMessages.Add($"{result.SuccessNum}、账号 {row.UserName} 导入成功");
            }
            catch (Exception ex) when (ex is ServiceException or DomainException)
            {
                result.FailureNum++;
                result.FailureMessages.Add($"{result.FailureNum}、账号 {row.UserName} 导入失败：{ex.Message}");
            }
        }

        return result;
    }

    private async Task ImportRowAsync(SysUserImportVo row, bool updateSupport, string passwordHash,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(row.UserName))
        {
            throw new ServiceException("用户账号不能为空");
        }
        if (string.IsNullOrWhiteSpace(row.NickName))
        {
            throw new ServiceException("用户昵称不能为空");
        }

        var deptId = await ResolveDeptIdAsync(row.DeptName, ct);
        var deptIds = await ResolveDeptIdsAsync(row.DeptName, row.PartTimeDeptNames, ct);
        var gender = await ResolveDictValueAsync("sys_user_gender", row.Gender, ct);
        var status = await ResolveDictValueAsync("sys_normal_disable", row.Status, ct);

        var existing = await repository.GetByUserNameAsync(row.UserName, ct);
        if (existing is null)
        {
            await InsertAsync(row, deptId, deptIds, gender, status, passwordHash, ct);
            return;
        }

        if (!updateSupport)
        {
            throw new ServiceException("账号已存在");
        }

        await UpdateAsync(existing, row, deptId, deptIds, gender, status, ct);
    }

    private async Task InsertAsync(SysUserImportVo row, long? deptId, List<long> deptIds,
        string? gender, string? status, string passwordHash, CancellationToken ct)
    {
        // W9-C4：新增分支与 AddSysUserCommand 同标准——主部门与兼职均须落在当前用户数据范围内
        await EnsureDeptsScopeAsync(deptIds, ct);

        if (!string.IsNullOrEmpty(row.PhoneNumber) && await repository.ExistsByPhoneAsync(row.PhoneNumber, null, ct))
        {
            throw new ServiceException("手机号码已存在");
        }
        if (!string.IsNullOrEmpty(row.Email) && await repository.ExistsByEmailAsync(row.Email, null, ct))
        {
            throw new ServiceException("邮箱账号已存在");
        }

        var entity = SysUser.Create(row.UserName, row.NickName, deptId, null, row.Email, row.PhoneNumber,
            gender, null, passwordHash, status, null);
        await repository.AddAsync(entity, ct);

        // 部门集合唯一写入点：关联表 + 主部门冗余列在同一事务内完成
        await repository.ReplaceDeptsAsync(entity.UserId, deptIds, deptId, ct);
    }

    private async Task UpdateAsync(SysUser existing, SysUserImportVo row, long? deptId, List<long> deptIds,
        string? gender, string? status, CancellationToken ct)
    {
        SysUserGuards.EnsureAllowed(existing.UserId);
        await SysUserGuards.EnsureDataScopeAsync(repository, currentUser, existing.UserId, ct);
        await EnsureDeptsScopeAsync(deptIds, ct);

        if (!string.IsNullOrEmpty(row.PhoneNumber)
            && await repository.ExistsByPhoneAsync(row.PhoneNumber, existing.UserId, ct))
        {
            throw new ServiceException("手机号码已存在");
        }
        if (!string.IsNullOrEmpty(row.Email)
            && await repository.ExistsByEmailAsync(row.Email, existing.UserId, ct))
        {
            throw new ServiceException("邮箱账号已存在");
        }

        existing.UpdateDetails(row.UserName, row.NickName, deptId, null, row.Email, row.PhoneNumber,
            gender, null, status, null);

        if (!await repository.UpdateAsync(existing, ct))
        {
            throw new ServiceException("更新失败，请联系管理员");
        }
        await repository.ReplaceDeptsAsync(existing.UserId, deptIds, deptId, ct);
        // 与编辑命令同语义：部门变更刷新在线会话权限快照，账号/昵称变更即时失效翻译缓存
        await sessionManager.RefreshByUserAsync(existing.UserId, ct);
        await translationCache.InvalidateAsync(TranslationTypes.UserIdToName, existing.UserId, ct);
        await translationCache.InvalidateAsync(TranslationTypes.UserIdToNickname, existing.UserId, ct);
    }

    /// <summary>主部门 + 兼职部门名称 → 本地部门 id 集合（主部门置首，去重）</summary>
    private async Task<List<long>> ResolveDeptIdsAsync(string? deptName, string? partTimeDeptNames,
        CancellationToken ct)
    {
        var ids = new List<long>();
        var primary = await ResolveDeptIdAsync(deptName, ct);
        if (primary.HasValue)
        {
            ids.Add(primary.Value);
        }

        if (string.IsNullOrWhiteSpace(partTimeDeptNames))
        {
            return ids;
        }

        foreach (var name in partTimeDeptNames.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var id = await ResolveDeptIdAsync(name, ct);
            if (id.HasValue && !ids.Contains(id.Value))
            {
                ids.Add(id.Value);
            }
        }
        return ids;
    }

    /// <summary>导入路径的部门数据范围校验：主部门与兼职均需可见，否则拒绝整行。</summary>
    private async Task EnsureDeptsScopeAsync(List<long> deptIds, CancellationToken ct)
    {
        foreach (var deptId in deptIds)
        {
            await SysUserGuards.EnsureDeptDataScopeAsync(deptRepository, currentUser, deptId, ct);
        }
    }

    /// <summary>部门名称 → ID（源 DeptExcelConverter：名称未匹配视为数据错误）</summary>
    private async Task<long?> ResolveDeptIdAsync(string? deptName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(deptName))
        {
            return null;
        }

        return await deptReader.GetIdByNameAsync(deptName.Trim(), ct)
               ?? throw new ServiceException($"部门'{deptName}'不存在");
    }

    /// <summary>字典标签 → 值（源 ExcelDictConvert：无法识别时回退原值，交由后续校验暴露）</summary>
    private async Task<string?> ResolveDictValueAsync(string dictType, string? label, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return null;
        }

        var value = await dictService.GetDictValueAsync(dictType, label, null, ct);
        return string.IsNullOrEmpty(value) ? label : value;
    }
}
