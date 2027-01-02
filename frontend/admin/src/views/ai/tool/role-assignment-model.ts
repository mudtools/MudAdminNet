import type { AiToolGrantDeltaItem, AiToolItem } from '@/api/ai/tool/model';
import type { ID } from '@/api/common';

import {
  ALL_CATEGORY,
  enabledRoleGrants,
  grantableTools,
  TOOL_CATEGORY_CODES,
} from './tool-filter';

/** 目标角色当前已出现在哪些工具的生效授权中（仅 enabled） */
export function checkedToolKeysForRole(
  items: AiToolItem[],
  roleId: ID,
): string[] {
  return items
    .filter(
      (item) =>
        item.requiresGrant &&
        enabledRoleGrants(item).some(
          (grant) => String(grant.roleId) === String(roleId),
        ),
    )
    .map((item) => item.toolKey);
}

/**
 * 按角色批量配置的差集计算：遍历全部可授权工具，仅针对目标角色
 * 计算新增/移除，绝不把该角色集合覆盖到其他角色上。
 */
export function computeRoleGrantDelta(
  items: AiToolItem[],
  roleId: ID,
  targetToolKeys: Iterable<string>,
): AiToolGrantDeltaItem[] {
  const target = new Set(targetToolKeys);
  const deltas: AiToolGrantDeltaItem[] = [];
  for (const item of items) {
    if (!item.requiresGrant) {
      continue;
    }
    const granted = enabledRoleGrants(item).some(
      (grant) => String(grant.roleId) === String(roleId),
    );
    const checked = target.has(item.toolKey);
    if (checked && !granted) {
      deltas.push({ addRoleIds: [roleId], toolKey: item.toolKey });
    } else if (!checked && granted) {
      deltas.push({ removeRoleIds: [roleId], toolKey: item.toolKey });
    }
  }
  return deltas;
}

/** 单工具抽屉的角色增删差集（仅比较生效角色） */
export function computeRoleChanges(
  originalEnabledIds: ID[],
  targetIds: ID[],
): { addedIds: ID[]; removedIds: ID[] } {
  const origin = new Set(originalEnabledIds.map((id) => String(id)));
  const target = new Set(targetIds.map((id) => String(id)));
  return {
    addedIds: targetIds.filter((id) => !origin.has(String(id))),
    removedIds: originalEnabledIds.filter((id) => !target.has(String(id))),
  };
}

export type RoleToolVisibility = 'all' | 'granted' | 'ungranted';

export interface RoleToolGroupQuery {
  category: string;
  keyword: string;
  visibility: RoleToolVisibility;
}

export interface RoleToolGroup {
  categoryCode: string;
  /** 本组内已勾选工具数（按该组全部可授权工具统计） */
  checkedCount: number;
  groupName: string;
  key: string;
  /** 当前筛选后命中的工具 */
  tools: AiToolItem[];
  totalCount: number;
}

function categoryOrder(code: string) {
  const index = (TOOL_CATEGORY_CODES as readonly string[]).indexOf(code);
  return index < 0 ? TOOL_CATEGORY_CODES.length : index;
}

/**
 * 按角色批量配置的分组列表：只包含可授权工具，按「来源大类 + 所属分组」成组，
 * 支持关键字、来源与已选/未选过滤；组内计数基于该组全部可授权工具。
 */
export function buildRoleToolGroups(
  items: AiToolItem[],
  query: RoleToolGroupQuery,
  checkedKeys: Iterable<string>,
): RoleToolGroup[] {
  const checked = new Set(checkedKeys);
  const keyword = query.keyword.trim().toLowerCase();
  const groups = new Map<string, RoleToolGroup>();
  const order: string[] = [];
  for (const tool of grantableTools(items)) {
    const groupKey = `${tool.categoryCode}::${tool.groupName ?? ''}`;
    let group = groups.get(groupKey);
    if (!group) {
      group = {
        categoryCode: tool.categoryCode,
        checkedCount: 0,
        groupName: tool.groupName ?? '',
        key: groupKey,
        tools: [],
        totalCount: 0,
      };
      groups.set(groupKey, group);
      order.push(groupKey);
    }
    group.totalCount += 1;
    const isChecked = checked.has(tool.toolKey);
    if (isChecked) {
      group.checkedCount += 1;
    }
    if (
      query.category !== ALL_CATEGORY &&
      tool.categoryCode !== query.category
    ) {
      continue;
    }
    if (
      keyword &&
      ![tool.displayName, tool.name].some((text) =>
        (text ?? '').toLowerCase().includes(keyword),
      )
    ) {
      continue;
    }
    if (query.visibility === 'granted' && !isChecked) {
      continue;
    }
    if (query.visibility === 'ungranted' && isChecked) {
      continue;
    }
    group.tools.push(tool);
  }
  return order
    .map((key) => groups.get(key))
    .filter((group): group is RoleToolGroup =>
      Boolean(group && group.tools.length > 0),
    )
    .sort(
      (left, right) =>
        categoryOrder(left.categoryCode) - categoryOrder(right.categoryCode) ||
        left.groupName.localeCompare(right.groupName, 'zh-CN'),
    );
}

/** 集合差量计数（用于「放弃/保存」摘要） */
export function countKeyDiff(
  initialKeys: Iterable<string>,
  targetKeys: Iterable<string>,
): { added: number; removed: number } {
  const initial = new Set(initialKeys);
  const target = new Set(targetKeys);
  let added = 0;
  let removed = 0;
  for (const key of target) {
    if (!initial.has(key)) {
      added += 1;
    }
  }
  for (const key of initial) {
    if (!target.has(key)) {
      removed += 1;
    }
  }
  return { added, removed };
}
