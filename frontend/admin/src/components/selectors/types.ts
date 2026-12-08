/** 选择器文案函数签名（`useI18n` 的 `t`）。 */
export type TranslateFn = (
  key: string,
  args?: Record<string, unknown>,
) => string;
