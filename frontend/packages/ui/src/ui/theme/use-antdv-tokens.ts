import type { UiStyleType } from '@mud/core/preferences';
import type { AliasToken } from 'antdv-next/dist/theme/internal';

import { computed } from 'vue';

import { usePreferences } from '@mud/core/preferences';

/**
 * 各全局界面风格对应的基础圆角。
 * antdv 的圆角 token 从这里派生，避免运行时注入的 :root 变量与静态 CSS 覆写互相覆盖。
 */
const UI_STYLE_BORDER_RADIUS: Record<UiStyleType, number> = {
  brisk: 4,
  card: 9,
  chrome: 10,
  plain: 0,
};

/**
 * antdv-next 的 seed token。
 *
 * antd 作为颜色真相源：这里只提供「用户可配置」的种子色（主色/成功/警告/错误）
 * 与圆角，其余中性色由 antd algorithm 派生，并通过 ConfigProvider 的 `cssVar`
 * 以 `--ant-*` 变量输出到 `:root`。
 *
 * `preferences.theme` 是 reactive（由 `PreferenceManager` 提供），因此用 computed 即可。
 */
export function useAntdvNextTokens() {
  const { preferences } = usePreferences();

  const tokens = computed<Partial<AliasToken>>(() => {
    const { colorError, colorPrimary, colorSuccess, colorWarning, uiStyle } =
      preferences.theme;

    return {
      borderRadius: UI_STYLE_BORDER_RADIUS[uiStyle],
      colorError,
      colorInfo: colorPrimary,
      colorPrimary,
      colorSuccess,
      colorWarning,
      // 调整基础弹层层级，避免下拉等组件被弹窗或最大化状态下的表格遮挡
      zIndexPopupBase: 2000,
    };
  });

  return {
    tokens,
  };
}
