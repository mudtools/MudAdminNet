import { loadLocaleMessages } from '@/locales';

// 组件统一通过 `@/locales` 暴露的 t 取文案；测试挂载前先装载中文语言包，
// 避免未安装 i18n 插件的 createApp 测试取不到翻译而回退为键名。
await loadLocaleMessages('zh-CN');
