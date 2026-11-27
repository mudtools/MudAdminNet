import type { ConfigProviderProps } from 'antdv-next';

export interface MudThemeProviderProps {
  /** 抽屉遮罩是否模糊，默认关闭 */
  drawerMaskBlur?: boolean;
  /** antd 语言包，由应用注入；Provider 不读取应用 settings */
  locale?: ConfigProviderProps['locale'];
  /** App 全局 message 最大条数，默认 1（与管理端现有行为一致） */
  messageMaxCount?: number;
  /** 弹窗遮罩是否模糊，默认关闭 */
  modalMaskBlur?: boolean;
}
