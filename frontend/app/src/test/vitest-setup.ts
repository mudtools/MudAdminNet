import type { Document as HappyDocument } from 'happy-dom';

import { loadLocaleMessages } from '@/locales';
import { PropertySymbol, Window } from 'happy-dom';
import { afterAll, assert, vi } from 'vitest';

// Vitest 将 window 和 document.defaultView 指向 Node 全局对象。
// 用原始窗口的计时器，在文件结束时取消 Vant 尚未执行的高度测量。
const domWindow = (document as unknown as HappyDocument)[
  PropertySymbol.defaultView
];
assert(domWindow instanceof Window);
vi.stubGlobal('setTimeout', domWindow.setTimeout.bind(domWindow));
vi.stubGlobal('clearTimeout', domWindow.clearTimeout.bind(domWindow));
afterAll(async () => {
  vi.unstubAllGlobals();
  await domWindow.happyDOM.abort();
});

// 组件统一通过 `@/locales` 暴露的 t 取文案；测试挂载前先装载中文语言包，
// 避免未安装 i18n 插件的 createApp 测试取不到翻译而回退为键名。
await loadLocaleMessages('zh-CN');
