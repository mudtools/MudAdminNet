import common from './langs/zh-CN/common.json';
import ui from './langs/zh-CN/ui.json';

/**
 * 中文核心词条的精简同步入口，仅供共享包单测构造 i18n 实例使用；
 * 生产代码仍经 `getLocaleMessages` 按命名空间异步加载，避免把语言包打进首屏。
 */
export const ZH_CORE_MESSAGES: Record<string, Record<string, unknown>> = {
  common,
  ui,
};
