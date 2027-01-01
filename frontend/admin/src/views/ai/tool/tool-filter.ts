import type {
  AiToolGrantDeltaItem,
  AiToolItem,
  AiToolRoleGrantItem,
} from '@/api/ai/tool/model';
import type { ID } from '@/api/common';

/** 前后端共用的来源大类稳定顺序（与后端 AiToolCategories 对齐） */
export const QUICK_CATEGORY_CODES = [
  'builtin',
  'business',
  'mcp',
  'skill',
  'retrieval',
] as const;
export const MORE_CATEGORY_CODES = ['agent', 'information', 'sandbox'] as const;
export const TOOL_CATEGORY_CODES = [
  ...QUICK_CATEGORY_CODES,
  ...MORE_CATEGORY_CODES,
] as const;

/** 展示用效果类型（与后端 AiToolEffectKinds 对齐，未归类不参与筛选） */
export const TOOL_EFFECT_KINDS = [
  'read',
  'proposal',
  'code',
  'network',
  'external',
] as const;

export const GRANT_STATE_FILTERS = [
  'all',
  'superAdminOnly',
  'granted',
  'invalidOnly',
  'grantFree',
] as const;

export const TOOL_SORT_KEYS = ['default', 'pendingFirst', 'nameAsc'] as const;

export type ToolGrantStateFilter = (typeof GRANT_STATE_FILTERS)[number];
export type ToolSortKey = (typeof TOOL_SORT_KEYS)[number];

export const ALL_CATEGORY = 'all';
export const ALL_EFFECT = 'all';
export const MAX_BATCH_TOOLS = 100;
export const MAX_KEPT_ROLE_NAMES = 1;

export interface ToolFilterState {
  category: string;
  effect: string;
  grantState: ToolGrantStateFilter;
  keyword: string;
  sort: ToolSortKey;
}

export function createDefaultToolFilters(): ToolFilterState {
  return {
    category: ALL_CATEGORY,
    effect: ALL_EFFECT,
    grantState: 'all',
    keyword: '',
    sort: 'default',
  };
}

/** 把任意来源的原始筛选值规范化为完整筛选状态（缺失或非法值回落默认） */
export function normalizeToolFilters(
  values?: null | Record<string, any>,
): ToolFilterState {
  const raw = values ?? {};
  const category = String(raw.category ?? ALL_CATEGORY);
  const effect = String(raw.effect ?? ALL_EFFECT);
  const grantState = String(raw.grantState ?? 'all') as ToolGrantStateFilter;
  const sort = String(raw.sort ?? 'default') as ToolSortKey;
  return {
    category:
      category === ALL_CATEGORY ||
      (TOOL_CATEGORY_CODES as readonly string[]).includes(category)
        ? category
        : ALL_CATEGORY,
    effect:
      effect === ALL_EFFECT ||
      (TOOL_EFFECT_KINDS as readonly string[]).includes(effect)
        ? effect
        : ALL_EFFECT,
    grantState: (GRANT_STATE_FILTERS as readonly string[]).includes(grantState)
      ? grantState
      : 'all',
    keyword: String(raw.keyword ?? ''),
    sort: (TOOL_SORT_KEYS as readonly string[]).includes(sort)
      ? sort
      : 'default',
  };
}

/** 生效中的角色授权：仅 state === 'enabled' 计入有效数量 */
export function enabledRoleGrants(item: AiToolItem): AiToolRoleGrantItem[] {
  return (item.roleGrants ?? []).filter((grant) => grant.state === 'enabled');
}

/** 失效角色授权：停用（disabled）或已删除（missing） */
export function invalidRoleGrants(item: AiToolItem): AiToolRoleGrantItem[] {
  return (item.roleGrants ?? []).filter((grant) => grant.state !== 'enabled');
}

export function activeRoleCount(item: AiToolItem): number {
  return enabledRoleGrants(item).length;
}

export function hasInvalidGrants(item: AiToolItem): boolean {
  return invalidRoleGrants(item).length > 0;
}

export type ToolGrantState = 'granted' | 'grantFree' | 'superAdminOnly';

/** 单状态徽章口径：免角色授权 / 仅超管可用 / 已授权 N 角色 */
export function toolGrantState(item: AiToolItem): ToolGrantState {
  if (!item.requiresGrant) {
    return 'grantFree';
  }
  return activeRoleCount(item) > 0 ? 'granted' : 'superAdminOnly';
}

/** 运行期对普通用户是否实际可见（免授权或至少命中一个启用角色） */
export function isToolGranted(item: AiToolItem): boolean {
  return !item.requiresGrant || activeRoleCount(item) > 0;
}

export function matchesToolKeyword(item: AiToolItem, keyword: string) {
  const normalized = keyword.trim().toLowerCase();
  if (!normalized) {
    return true;
  }
  return [item.displayName, item.name, item.toolKey, item.description].some(
    (text) => (text ?? '').toLowerCase().includes(normalized),
  );
}

function matchesGrantStateFilter(
  item: AiToolItem,
  filter: ToolGrantStateFilter,
) {
  switch (filter) {
    case 'granted': {
      return item.requiresGrant && activeRoleCount(item) > 0;
    }
    case 'grantFree': {
      return !item.requiresGrant;
    }
    case 'invalidOnly': {
      return hasInvalidGrants(item);
    }
    case 'superAdminOnly': {
      return item.requiresGrant && activeRoleCount(item) === 0;
    }
    default: {
      return true;
    }
  }
}

export function filterToolItems(
  items: AiToolItem[],
  filters: ToolFilterState,
): AiToolItem[] {
  return items.filter((item) => {
    if (
      filters.category !== ALL_CATEGORY &&
      item.categoryCode !== filters.category
    ) {
      return false;
    }
    if (filters.effect !== ALL_EFFECT && item.effectKind !== filters.effect) {
      return false;
    }
    if (!matchesGrantStateFilter(item, filters.grantState)) {
      return false;
    }
    return matchesToolKeyword(item, filters.keyword);
  });
}

function pendingRank(item: AiToolItem): number {
  if (hasInvalidGrants(item)) {
    return 0;
  }
  if (!item.requiresGrant) {
    return 3;
  }
  return activeRoleCount(item) === 0 ? 1 : 2;
}

export function sortToolItems(
  items: AiToolItem[],
  sort: ToolSortKey,
): AiToolItem[] {
  if (sort === 'default') {
    return items;
  }
  if (sort === 'nameAsc') {
    return [...items].sort((left, right) =>
      left.displayName.localeCompare(right.displayName, 'zh-CN'),
    );
  }
  return [...items].sort(
    (left, right) =>
      pendingRank(left) - pendingRank(right) ||
      left.displayName.localeCompare(right.displayName, 'zh-CN'),
  );
}

/** 本地全量模式的筛选 + 排序入口（供 useDualViewList.localFilter 直接使用） */
export function selectToolItems(
  items: AiToolItem[],
  rawFilters?: null | Record<string, any>,
): AiToolItem[] {
  const filters = normalizeToolFilters(rawFilters);
  return sortToolItems(filterToolItems(items, filters), filters.sort);
}

/** 来源分面计数：忽略来源维度但保留其他筛选条件 */
export function countToolsByCategory(
  items: AiToolItem[],
  filters: ToolFilterState,
): Record<string, number> {
  const base = filterToolItems(items, { ...filters, category: ALL_CATEGORY });
  const counts: Record<string, number> = { [ALL_CATEGORY]: base.length };
  for (const code of TOOL_CATEGORY_CODES) {
    counts[code] = 0;
  }
  for (const item of base) {
    counts[item.categoryCode] = (counts[item.categoryCode] ?? 0) + 1;
  }
  return counts;
}

/** 数据中至少存在 1 项的效果类型，用于减少空选项噪声 */
export function availableEffectKinds(items: AiToolItem[]): string[] {
  const present = new Set(
    items.map((item) => item.effectKind).filter(Boolean) as string[],
  );
  return TOOL_EFFECT_KINDS.filter((kind) => present.has(kind));
}

export function hasActiveToolFilters(filters: ToolFilterState): boolean {
  return (
    filters.category !== ALL_CATEGORY ||
    filters.effect !== ALL_EFFECT ||
    filters.grantState !== 'all' ||
    filters.sort !== 'default' ||
    filters.keyword.trim() !== ''
  );
}

/** 筛选结果中「仅超管可用」的工具数（结果栏计数） */
export function countPendingSuperAdmin(items: AiToolItem[]): number {
  return items.filter(
    (item) => item.requiresGrant && activeRoleCount(item) === 0,
  ).length;
}

/** 可授权工具（内置免授权工具不进入角色批量配置勾选） */
export function grantableTools(items: AiToolItem[]): AiToolItem[] {
  return items.filter((item) => item.requiresGrant);
}

export function builtinToolCount(items: AiToolItem[]): number {
  return items.filter((item) => !item.requiresGrant).length;
}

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
