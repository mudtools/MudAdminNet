import tokens from './tokens.css?inline';

const tokenValues = new Map(
  [...tokens.matchAll(/(--mud-[\w-]+):\s*([^;]+);/g)].map(([, name, value]) => [
    name,
    value?.trim() ?? '',
  ]),
);

function readToken(name: string) {
  const value = tokenValues.get(name);
  if (!value) {
    throw new Error(`缺少设计令牌：${name}`);
  }
  return value;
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
