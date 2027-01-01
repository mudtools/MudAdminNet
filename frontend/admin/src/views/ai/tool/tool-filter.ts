import type { AiToolItem, AiToolRoleGrantItem } from '@/api/ai/tool/model';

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

/** 关键词匹配：工具名称、工具标识、授权键与说明（统一小写包含匹配） */
function matchesToolKeyword(item: AiToolItem, keyword: string) {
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

/** 从路由 query 初始化筛选：只接受合法枚举值，缺失或非法回落默认 */
export function toolFiltersFromQuery(
  query: Record<string, unknown> | undefined,
): ToolFilterState {
  const read = (key: string) =>
    typeof query?.[key] === 'string' ? (query[key] as string) : undefined;
  return normalizeToolFilters({
    category: read('category'),
    grantState: read('grantState'),
    keyword: read('keyword'),
  });
}

/** 序列化筛选到路由 query：默认值不写入，避免污染地址栏 */
export function toolFiltersToQuery(
  filters: ToolFilterState,
): Record<string, string> {
  const query: Record<string, string> = {};
  if (filters.category !== ALL_CATEGORY) {
    query.category = filters.category;
  }
  if (filters.grantState !== 'all') {
    query.grantState = filters.grantState;
  }
  const keyword = filters.keyword.trim();
  if (keyword) {
    query.keyword = keyword;
  }
  return query;
}

/** 卡片视图是否启用分组小标题（仅默认排序且来源为全部或 MCP） */
export function shouldGroupToolCards(filters: ToolFilterState): boolean {
  return (
    filters.sort === 'default' &&
    (filters.category === ALL_CATEGORY || filters.category === 'mcp')
  );
}

/** 卡片分组键：MCP 按服务名分组，其余按来源大类 */
export function toolGroupKey(item: AiToolItem, category: string): string {
  return category === 'mcp' ? (item.groupName ?? '') : item.categoryCode;
}

/** 按分组键统计筛选结果数量，供卡片分组小标题展示 */
export function countToolGroups(
  items: AiToolItem[],
  category: string,
): Record<string, number> {
  const counts: Record<string, number> = {};
  for (const item of items) {
    const key = toolGroupKey(item, category);
    counts[key] = (counts[key] ?? 0) + 1;
  }
  return counts;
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
