import tokens from './tokens.css?inline';

/**
 * 将令牌 CSS 解析为「名称 -> 值」映射；导出供单测校验解析与缺令牌语义。
 * @param css 令牌样式表文本
 */
export function parseDesignTokens(css: string): Map<string, string> {
  return new Map(
    [...css.matchAll(/(--mud-[\w-]+):\s*([^;]+);/g)].map(([, name, value]) => [
      name as string,
      value?.trim() ?? '',
    ]),
  );
}

/** 读取令牌值，缺失或为空时抛错，避免静默产出空样式。 */
export function readDesignToken(
  tokens: ReadonlyMap<string, string>,
  name: string,
): string {
  const value = tokens.get(name);
  if (!value) {
    throw new Error(`缺少设计令牌：${name}`);
  }
  return value;
}

const tokenValues = parseDesignTokens(tokens);

function readToken(name: string) {
  return readDesignToken(tokenValues, name);
}

const primary = readToken('--mud-color-primary');
const primaryHover = readToken('--mud-color-primary-hover');
const success = readToken('--mud-color-success');
const warning = readToken('--mud-color-warning');
const danger = readToken('--mud-color-danger');
const purple = readToken('--mud-color-purple');
const cyan = readToken('--mud-color-cyan');
const neutral = readToken('--mud-color-neutral');
const surface = readToken('--mud-color-surface');

export const brandTokens = {
  cyan,
  danger,
  gradientEnd: readToken('--mud-color-primary-gradient-end'),
  neutral,
  primary,
  primaryHover,
  purple,
  success,
  surface,
  warning,
  chartPalette: [primary, success, warning, danger, purple, cyan, neutral],
  statusPalette: [primary, warning, danger, purple, success, cyan, neutral],
};
