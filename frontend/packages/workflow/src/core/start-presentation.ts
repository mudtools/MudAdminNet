import type { StartableDefinition } from './runtime-types.js';
import type { WorkflowStartUsage } from './start-history.js';

/** 图标键白名单：服务端只校验格式，渲染能力在前端；未知键回退 general。 */
export const START_ICON_KEYS = [
  'calendar',
  'leave',
  'travel',
  'overtime',
  'expense',
  'purchase',
  'seal',
  'contract',
  'general',
] as const;

export type StartIconKey = (typeof START_ICON_KEYS)[number];

/** 分类/流程稳定散列色板（同一分类恒同色）。 */
export const START_COLOR_PALETTE = [
  '#2f6bff',
  '#13a8a8',
  '#52c41a',
  '#faad14',
  '#f5222d',
  '#722ed1',
  '#eb2f96',
  '#08979c',
] as const;

export const START_UNCATEGORIZED = '未分类';

export interface TextSegment {
  hit: boolean;
  text: string;
}

export interface StartSection {
  items: StartableDefinition[];
  key: string;
  title: string;
}

export function normalizeStartIconKey(value?: null | string): StartIconKey {
  const key = (value ?? '').trim().toLowerCase();
  return (START_ICON_KEYS as readonly string[]).includes(key)
    ? (key as StartIconKey)
    : 'general';
}

function hashSeed(seed: string): number {
  let hash = 0;
  for (const char of seed) {
    hash = (hash * 31 + (char.codePointAt(0) ?? 0)) % 100_000;
  }
  return hash;
}

/** 定义色优先；否则按分类 id（缺省用定义 id）散列到 8 色板。 */
export function resolveStartColor(
  item: Pick<StartableDefinition, 'category' | 'color' | 'definitionId'>,
): string {
  const configured = (item.color ?? '').trim();
  if (/^#[0-9a-f]{6}$/i.test(configured)) {
    return configured;
  }
  const seed = (item.category ?? '').trim() || String(item.definitionId);
  const index = hashSeed(seed) % START_COLOR_PALETTE.length;
  return START_COLOR_PALETTE[index] ?? START_COLOR_PALETTE[0];
}

/** 搜索口径：流程名/表单名/流程编码/分类名，忽略大小写与首尾空格。 */
export function matchStartable(
  item: StartableDefinition,
  keyword: string,
): boolean {
  const kw = keyword.trim().toLowerCase();
  if (!kw) return true;
  return [item.flowName, item.formName, item.flowCode, item.categoryName].some(
    (value) => (value ?? '').toLowerCase().includes(kw),
  );
}

/** 命中高亮用文本分段，不使用 v-html。 */
export function segmentText(text: string, keyword: string): TextSegment[] {
  const kw = keyword.trim();
  if (!kw) return [{ hit: false, text }];
  const lowerText = text.toLowerCase();
  const lowerKw = kw.toLowerCase();
  const segments: TextSegment[] = [];
  let cursor = 0;
  for (;;) {
    const index = lowerText.indexOf(lowerKw, cursor);
    if (index < 0) {
      if (cursor < text.length) {
        segments.push({ hit: false, text: text.slice(cursor) });
      }
      return segments;
    }
    if (index > cursor) {
      segments.push({ hit: false, text: text.slice(cursor, index) });
    }
    segments.push({ hit: true, text: text.slice(index, index + kw.length) });
    cursor = index + kw.length;
  }
}

/** 分类分组：顺序取服务端返回顺序，未分类置底；搜索时忽略分组。 */
export function groupStartables(items: StartableDefinition[]): StartSection[] {
  const map = new Map<string, StartableDefinition[]>();
  for (const item of items) {
    const title = item.categoryName?.trim() || START_UNCATEGORIZED;
    const bucket = map.get(title);
    if (bucket) {
      bucket.push(item);
    } else {
      map.set(title, [item]);
    }
  }
  return [...map.entries()]
    .map(([title, list]) => ({
      key: `cat:${title}`,
      title,
      items: list,
    }))
    .sort((left, right) => {
      const leftBottom = left.title === START_UNCATEGORIZED ? 1 : 0;
      const rightBottom = right.title === START_UNCATEGORIZED ? 1 : 0;
      return leftBottom - rightBottom;
    });
}

/**
 * 常用排序：服务端 90 天统计优先，本地记录只作提交后的乐观更新兜底。
 * `includeUnused` 为 true 时保留未发起过的流程（工作台固定展示前 N 条）。
 * 返回新数组，不改动入参顺序。
 */
export function rankFrequentStartables(
  items: StartableDefinition[],
  usage: WorkflowStartUsage,
  limit = 8,
  includeUnused = false,
): StartableDefinition[] {
  const stat = (item: StartableDefinition) => {
    const local = usage[String(item.definitionId)];
    const serverCount = item.usageCount ?? 0;
    const serverLast = item.lastStartAt ? Date.parse(item.lastStartAt) || 0 : 0;
    const localCount = local?.count ?? 0;
    const localLast = local?.lastAt ?? 0;
    return {
      count: serverCount + localCount,
      lastAt: Math.max(serverLast, localLast),
    };
  };
  return items
    .map((item, index) => ({ index, item, stat: stat(item) }))
    .filter((entry) => includeUnused || entry.stat.count > 0)
    .sort(
      (left, right) =>
        right.stat.count - left.stat.count ||
        right.stat.lastAt - left.stat.lastAt ||
        left.index - right.index,
    )
    .slice(0, limit)
    .map((entry) => entry.item);
}
