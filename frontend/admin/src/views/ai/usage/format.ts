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
