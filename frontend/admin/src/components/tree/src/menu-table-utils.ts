import type { MenuOption } from '@/api/system/menu/model';

import type { MenuPermissionOption } from './data';

import { findGroupParentIds } from '@/utils';
import { uniq } from 'lodash-es';

export function matchesKeyword(item: MenuPermissionOption, text: string) {
  const label = String(item.label ?? '').toLowerCase();
  const perms = String(item.perms ?? '').toLowerCase();
  if (label.includes(text) || perms.includes(text)) {
    return true;
  }
  return (item.permissions ?? []).some(
    (permission) =>
      String(permission.label ?? '')
        .toLowerCase()
        .includes(text) ||
      String(permission.perms ?? '')
        .toLowerCase()
        .includes(text),
  );
}

/**
 * 关键词命中的节点 + 其祖先（只过滤展示，不改勾选）。
 * null 表示无关键词、全部可见。
 */
export function filterVisibleIds(
  menus: MenuPermissionOption[],
  keyword: string,
): null | Set<number | string> {
  const text = keyword.trim().toLowerCase();
  if (!text) {
    return null;
  }
  const keep = new Set<number | string>();
  const walk = (nodes: MenuPermissionOption[]): boolean => {
    let matched = false;
    nodes.forEach((item) => {
      const selfMatched = matchesKeyword(item, text);
      const childMatched =
        item.children && item.children.length > 0
          ? walk(item.children as MenuPermissionOption[])
          : false;
      if (selfMatched || childMatched) {
        keep.add(item.id);
        matched = true;
      }
    });
    return matched;
  };
  walk(menus);
  return keep;
}

/** 菜单节点与按钮节点 ID 索引：计数时区分"菜单/目录"与"按钮" */
export function indexMenuNodes(
  menus: MenuPermissionOption[],
  menuNodeIds: Set<number | string>,
  buttonNodeIds: Set<number | string>,
) {
  menus.forEach((item) => {
    if (item.menuType === 'F') {
      buttonNodeIds.add(item.id);
    } else {
      menuNodeIds.add(item.id);
    }
    item.permissions?.forEach((permission) => {
      buttonNodeIds.add(permission.id);
    });
    if (item.children && item.children.length > 0) {
      indexMenuNodes(
        item.children as MenuPermissionOption[],
        menuNodeIds,
        buttonNodeIds,
      );
    }
  });
}

export function countCheckedKeys(
  keys: (number | string)[],
  menuNodeIds: Set<number | string>,
  buttonNodeIds: Set<number | string>,
) {
  let menus = 0;
  let buttons = 0;
  keys.forEach((key) => {
    if (buttonNodeIds.has(key)) {
      buttons += 1;
    } else if (menuNodeIds.has(key)) {
      menus += 1;
    }
  });
  return { buttons, menus };
}

/**
 * 获取勾选的key
 * @param records 行记录列表
 * @param addCurrent 是否添加当前行的id
 */
function getKeys(records: MenuPermissionOption[], addCurrent: boolean) {
  const allKeys: (number | string)[] = [];
  records.forEach((item) => {
    if (item.children && item.children.length > 0) {
      const keys = getKeys(item.children as MenuPermissionOption[], addCurrent);
      allKeys.push(...keys);
    } else {
      if (addCurrent) {
        allKeys.push(item.id);
      }
      if (item.permissions && item.permissions.length > 0) {
        const ids = item.permissions
          .filter((m) => m.checked === true)
          .map((m) => m.id);
        allKeys.push(...ids);
      }
    }
  });
  return uniq(allKeys);
}

interface CollectCheckedKeysOptions {
  allRecords: MenuPermissionOption[];
  association: boolean;
  checkedRecords: MenuPermissionOption[];
  menus: MenuOption[];
}

export function collectCheckedKeys({
  allRecords,
  association,
  checkedRecords,
  menus,
}: CollectCheckedKeysOptions) {
  if (association) {
    const nodeKeys = getKeys(checkedRecords, true);
    const parentIds = findGroupParentIds(menus, nodeKeys);
    return uniq([...parentIds, ...nodeKeys]);
  }
  // 节点独立：勾选行 + 已勾选权限合并去重
  const checkedIds = checkedRecords.map((item) => item.id);
  const permissionIds = getKeys(allRecords, false);
  return uniq([...checkedIds, ...permissionIds]);
}
