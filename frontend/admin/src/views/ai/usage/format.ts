/** 用量看板数值展示：Token 用 K/M/B 紧凑单位，耗时按 ms/s/min 自动换算；精确值由调用方以 title 悬浮展示 */
const compactFormatter = new Intl.NumberFormat('en-US', {
  maximumFractionDigits: 2,
  notation: 'compact',
});

const exactFormatter = new Intl.NumberFormat('en-US');

export interface DurationDisplay {
  decimals: number;
  suffix: string;
  value: number;
}

export function formatCompactNumber(value: number) {
  return compactFormatter.format(Number.isFinite(value) ? value : 0);
}

export function formatExactNumber(value: number) {
  return exactFormatter.format(Number.isFinite(value) ? value : 0);
}

export function durationDisplay(value: number): DurationDisplay {
  const numeric = Number.isFinite(value) && value > 0 ? value : 0;
  if (numeric < 1000) {
    return { decimals: 0, suffix: ' ms', value: Math.round(numeric) };
  }
  if (numeric < 60_000) {
    return { decimals: 1, suffix: ' s', value: numeric / 1000 };
  }
  return { decimals: 1, suffix: ' min', value: numeric / 60_000 };
}

export function formatDurationMs(value: number) {
  const display = durationDisplay(value);
  if (display.suffix === ' ms') {
    return `${formatExactNumber(display.value)} ms`;
  }
  return `${Number(display.value.toFixed(1))}${display.suffix}`;
}
/** 场景标签配色：未知场景退化为中性灰，避免各页面各写一份映射产生口径漂移 */
export const SCENE_COLORS: Record<string, string> = {
  chat: 'blue',
  index: 'orange',
  memory: 'purple',
  retrieval: 'cyan',
};

/** 场景配色：已知场景取色，未知/空场景回退中性灰 default */
export function usageSceneColor(scene?: null | string): string {
  return (scene ? SCENE_COLORS[scene] : undefined) ?? 'default';
}

/** 场景文案键：未知场景返回 undefined，由调用方原样展示原始值 */
export function usageSceneLabelKey(scene?: null | string): string | undefined {
  switch (scene) {
    case 'chat':
      return 'pages.ai.usage.scenes.chat';
    case 'index':
      return 'pages.ai.usage.scenes.index';
    case 'memory':
      return 'pages.ai.usage.scenes.memory';
    case 'retrieval':
      return 'pages.ai.usage.scenes.retrieval';
    default:
      return undefined;
  }
}

/** 成功率：调用数为 0 时按 0 处理，整体与单行共用同一口径 */
export function usageRate(calls: number, failures: number): number {
  return calls === 0 ? 0 : (calls - failures) / calls;
}

/** 比例转百分比文案（0~1 → 一位小数百分比） */
export function formatRatePercent(value: number): string {
  return `${(value * 100).toFixed(1)}%`;
}
