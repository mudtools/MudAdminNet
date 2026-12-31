import type { DeptTree, User } from '@/api/system/user/model';
import type { PermissionCode } from '@mud/foundation';
import type {
  SelectorGroup,
  SelectorItem,
  SelectorSource,
} from '@mud/selectors';
import type {
  SelectorColumn,
  SelectorLabels,
  SelectorStatusOption,
} from '@mud/ui/business/selector';

import type { TranslateFn } from '../types';

import { getDeptTree, userList } from '@/api/system/user';
import { useAccess } from '@/components/access';

import {
  fetchAllRows,
  initialResolvePageSize,
  ResolvePageSize,
} from '../fetch-all';

const USER_LIST_PERMISSION: PermissionCode = 'system:user:list';

const SOURCE_ID = 'admin-user';

export interface UserSelectorOptions {
  /**
   * 是否将停用用户置灰不可选（默认 true）。
   * 纯筛选场景（如访问日志、额度查询）可传 false 以便按历史记录查询停用账号。
   */
  disableInactive?: boolean;
}

/** 用户是否已停用：正常状态为 `0` 之外的值都按停用处理 */
export function isUserInactive(user: User): boolean {
  return (
    user.status !== undefined &&
    user.status !== null &&
    String(user.status) !== '0'
  );
}

export function toUserItem(
  user: User,
  options: UserSelectorOptions = {},
): SelectorItem {
  const key = String(user.userId ?? '');
  const disableInactive = options.disableInactive ?? true;
  return {
    description: [user.userName, user.phoneNumber].filter(Boolean).join(' · '),
    disabled: disableInactive && isUserInactive(user),
    key,
    label: user.nickName || user.userName || key,
    raw: user,
    status: user.status,
  };
}

export function userStatusOptions(t: TranslateFn): SelectorStatusOption[] {
  return [
    { label: t('pages.components.userSelect.statusNormal'), value: '0' },
    { label: t('pages.components.userSelect.statusDisabled'), value: '1' },
  ];
}

export function userSelectorLabels(t: TranslateFn): SelectorLabels {
  return {
    keywordPlaceholder: t('pages.components.userSelect.keywordPlaceholder'),
    multiTitle: t('pages.components.userSelect.multiTitle'),
    title: t('pages.components.userSelect.title'),
  };
}

export function userSelectorColumns(t: TranslateFn): SelectorColumn[] {
  return [
    { key: 'label', title: t('pages.components.userSelect.userColumn') },
    {
      key: 'status',
      title: t('pages.components.userSelect.statusColumn'),
      width: 80,
    },
  ];
}

function toGroups(nodes: DeptTree[]): SelectorGroup[] {
  return nodes.map((node) => ({
    children: node.children?.length ? toGroups(node.children) : undefined,
    key: String(node.id),
    label: node.label,
  }));
}

/**
 * 管理端用户数据源。
 *
 * 走 `/system/user/list`：支持 `keyword`（昵称/账号/手机号模糊）、`deptId` 部门树、
 * `status`、`userIds` 白名单与 `excludeUserIds` 排除，与后端 `GetSysUserPageQuery` 一一对应。
 */
export function createUserSelectorSource(
  options: UserSelectorOptions = {},
): SelectorSource {
  // 无 user:list 权限的角色直接退化为 ID 输入，避免弹窗里点开一片空白
  const { hasAccessByCodes } = useAccess();
  const toItem = (row: User) => toUserItem(row, options);
  return {
    available: () => hasAccessByCodes([USER_LIST_PERMISSION]),
    capabilities: { group: true, resolve: true },
    async groups() {
      return toGroups((await getDeptTree()) ?? []);
    },
    id: SOURCE_ID,
    async resolve(keys) {
      if (keys.length === 0) {
        return [];
      }
      const joined = keys.join(',');
      const rows = await fetchAllRows(
        (pageNum, pageSize) =>
          userList({
            pageNum,
            pageSize,
            userIds: joined,
          }),
        Math.min(ResolvePageSize, initialResolvePageSize(keys.length)),
      );
      return rows.map(toItem);
    },
    async search(query) {
      const result = await userList({
        deptId: query.groupId,
        excludeUserIds: query.excludeKeys?.length
          ? query.excludeKeys.join(',')
          : undefined,
        keyword: query.keyword,
        pageNum: query.pageNum,
        pageSize: query.pageSize,
        status: query.status,
        userIds: query.allowKeys?.length
          ? query.allowKeys.join(',')
          : undefined,
      });
      return {
        rows: (result.rows ?? []).map(toItem),
        total: result.total ?? 0,
      };
    },
  };
}
