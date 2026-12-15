import { computed } from 'vue';

import { $t } from '@/locales';
import { getBrandTexts } from '@mud/core/branding';

/**
 * 移动端应用名称（品牌名 + 端类型副标题）。
 * 构建期取 `@mud/core/branding` 默认值，登录后由 `loadBrandSettings` 用系统参数覆盖。
 */
export function useAppName() {
  return computed(() => {
    const { name, subtitle } = getBrandTexts('app', (key) =>
      String($t(key)),
    );
    return `${name} ${subtitle}`;
  });
}
