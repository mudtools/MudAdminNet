import type { AliasToken } from 'antdv-next/dist/theme/internal';

import { computed } from 'vue';

import { usePreferences } from '@mud/core/preferences';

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
    const {
      borderRadius,
      colorError,
      colorPrimary,
      colorSuccess,
      colorWarning,
    } = preferences.theme;

    return {
      borderRadius,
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
