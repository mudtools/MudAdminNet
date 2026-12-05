import { config } from '@vue/test-utils';

import { localeRuntime } from '@/locales';
import { getLocaleMessages } from '@mud/ui/locales';

// 组件统一使用 `$t` / `useI18n()`，测试必须安装同一份 i18n 实例并加载中文语言包，
// 否则 key 化后的组件在挂载阶段会因取不到翻译函数而失败。
const bundle = await getLocaleMessages('zh-CN');
localeRuntime.i18n.global.setLocaleMessage('zh-CN', bundle?.default ?? {});
localeRuntime.i18n.global.locale.value = 'zh-CN';

config.global.plugins = [localeRuntime.i18n];
