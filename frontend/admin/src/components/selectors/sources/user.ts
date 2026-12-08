import type { DeptTree, User } from '@/api/system/user/model';
import type {
  SelectorGroup,
  SelectorItem,
  SelectorSource,
} from '@mud/selectors';
import type {
  SelectorColumn,
  SelectorStatusOption,
} from '@mud/ui/business/selector';

import type { TranslateFn } from '../types';

import { getDeptTree, userList } from '@/api/system/user';
import { useAccess } from '@/components/access';

const SOURCE_ID = 'admin-user';
/** 回显接口单次上限：用户列表走分页接口，按 key 数量收敛页大小即可 */
const RESOLVE_PAGE_SIZE = 500;

export function toUserItem(user: User): SelectorItem {
  const key = String(user.userId ?? '');
  return {
    description: [user.userName, user.phoneNumber].filter(Boolean).join(' · '),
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

export function userSelectorColumns(t: TranslateFn): SelectorColumn[] {
  return [{ key: 'label', title: t('pages.components.userSelect.userColumn') }];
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
export function createUserSelectorSource(): SelectorSource {
  // 无 user:list 权限的角色直接退化为 ID 输入，避免弹窗里点开一片空白
  const { hasAccessByCodes } = useAccess();
  return {
    available: () => hasAccessByCodes(['system:user:list']),
    capabilities: { group: true, resolve: true },
    async groups() {
      return toGroups((await getDeptTree()) ?? []);
    },
    id: SOURCE_ID,
    async resolve(keys) {
      if (keys.length === 0) {
        return [];
      }
      const result = await userList({
        pageNum: 1,
        pageSize: Math.min(RESOLVE_PAGE_SIZE, Math.max(keys.length, 20)),
        userIds: keys.join(','),
      });
      return (result.rows ?? []).map(toUserItem);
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
        rows: (result.rows ?? []).map(toUserItem),
        total: result.total ?? 0,
      };
    },
  };
}
