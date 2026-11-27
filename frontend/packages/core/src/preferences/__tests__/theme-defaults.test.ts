import { brandTokens } from '@mud/styles/theme';
import { describe, expect, it } from 'vitest';

import { defaultPreferences } from '../config';

/**
 * 主题种子色的唯一真相源是 `defaultPreferences`（取自 `brandTokens`）。
 * 应用侧只允许覆盖产品差异字段，不得重复声明种子色/圆角（见 D6 / 方案 §3.2）。
 */
describe('defaultPreferences.theme', () => {
  it('种子色与品牌令牌一致', () => {
    expect(defaultPreferences.theme.colorPrimary).toBe(brandTokens.primary);
    expect(defaultPreferences.theme.colorSuccess).toBe(brandTokens.success);
    expect(defaultPreferences.theme.colorWarning).toBe(brandTokens.warning);
    expect(defaultPreferences.theme.colorError).toBe(brandTokens.danger);
  });

  it('圆角为 6px（与 antd borderRadius 对齐）', () => {
    expect(defaultPreferences.theme.borderRadius).toBe(6);
  });
});
