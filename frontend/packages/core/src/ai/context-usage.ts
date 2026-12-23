import type { AiContextUsageCategory } from '@mud/contracts/ai';

export const CONTEXT_USAGE_CATEGORY_ORDER = [
  'systemPrompt',
  'knowledge',
  'tools',
  'mcp',
  'skills',
  'messages',
] as const;

type ContextUsageCategoryKey = (typeof CONTEXT_USAGE_CATEGORY_ORDER)[number];

const categoryColors: Readonly<Record<ContextUsageCategoryKey, string>> = {
  systemPrompt: '#3b82f6',
  knowledge: '#8b5cf6',
  tools: '#22c55e',
  mcp: '#06b6d4',
  skills: '#f59e0b',
  messages: '#f97316',
};

export const CONTEXT_USAGE_CATEGORY_COLORS: Readonly<Record<string, string>> =
  categoryColors;

export interface ContextUsageSegment {
  color: string;
  key: string;
  percent: number;
  tokens: number;
}

function formatUnit(value: number, unit: string): string {
  return `${Number(value.toFixed(2))}${unit}`;
}

/** 紧凑 token 格式化：小于 1000 取整数，千级用 K（最多两位小数去尾零），百万级用 M。 */
export function formatCompactTokens(tokens: number): string {
  if (!Number.isFinite(tokens) || tokens <= 0) {
    return '0';
  }
  if (tokens < 1000) {
    return String(Math.round(tokens));
  }
  if (tokens < 1_000_000) {
    return formatUnit(tokens / 1000, 'K');
  }
  return formatUnit(tokens / 1_000_000, 'M');
}

/** 过滤未知键与非正 token 项，按固定顺序排序，并计算相对预算（超预算按总和）的堆叠宽度百分比。 */
export function resolveContextUsageSegments(
  breakdown?: AiContextUsageCategory[] | null,
  budgetTokens = 0,
): ContextUsageSegment[] {
  if (!breakdown?.length) {
    return [];
  }
  const merged = new Map<string, number>();
  for (const item of breakdown) {
    const color = item?.key
      ? CONTEXT_USAGE_CATEGORY_COLORS[item.key]
      : undefined;
    if (!color || !Number.isFinite(item.tokens)) {
      continue;
    }
    merged.set(
      item.key,
      (merged.get(item.key) ?? 0) + Math.max(0, item.tokens),
    );
  }
  const sorted = CONTEXT_USAGE_CATEGORY_ORDER.map((key) => ({
    color: categoryColors[key],
    key,
    tokens: merged.get(key) ?? 0,
  })).filter((item) => item.tokens > 0);

  const sum = sorted.reduce((total, item) => total + item.tokens, 0);
  const denominator = Math.max(budgetTokens, sum, 1);
  return sorted.map((item) => ({
    ...item,
    percent: Number(((item.tokens / denominator) * 100).toFixed(2)),
  }));
}
