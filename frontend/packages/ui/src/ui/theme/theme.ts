import type { ConfigProviderProps } from 'antdv-next';
import type { AliasToken } from 'antdv-next/dist/theme/internal';

import { theme as antdTheme } from 'antdv-next';

interface CreateAntdvThemeOptions {
  /** 是否启用 antd 紧凑模式算法 */
  compact?: boolean;
  /** 是否为暗色模式 */
  isDark: boolean;
  /** 用户可配置的种子色与圆角 */
  tokens?: Partial<AliasToken>;
}

/**
 * 组装 antd ConfigProvider 的主题配置。
 *
 * 这里是「主题唯一装配」的纯函数部分：不读偏好、不依赖应用上下文，
 * 便于单测与两端复用。`MudThemeProvider` 只负责提供 `compact` / `isDark` / `tokens`。
 *
 * 约定：
 * - `cssVar.key = 'ant'` 让全套 token 以 `--ant-*` 输出到 `:root`，作为颜色真相源；
 * - `hashed: false` 保证 `--ant-*` 变量名稳定，可被 tailwind 与自定义层引用；
 * - `Form.itemMarginBottom = 16` 收紧表单行间距（antd 默认 24px 在双列表单里偏空）。
 */
export function createAntdvTheme({
  compact = false,
  isDark,
  tokens,
}: CreateAntdvThemeOptions): ConfigProviderProps['theme'] {
  const algorithm = isDark
    ? [antdTheme.darkAlgorithm]
    : [antdTheme.defaultAlgorithm];

  if (compact) {
    algorithm.push(antdTheme.compactAlgorithm);
  }

  return {
    algorithm,
    cssVar: { key: 'ant' },
    components: {
      Form: { itemMarginBottom: 16 },
    },
    hashed: false,
    token: tokens,
  };
}
