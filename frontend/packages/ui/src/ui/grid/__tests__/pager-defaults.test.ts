import { createI18n } from 'vue-i18n';

import { ZH_CORE_MESSAGES } from '@mud/foundation/i18n/zh-core-messages';
import { describe, expect, it } from 'vitest';

import { createPageCountSlot, DEFAULT_PAGER_CONFIG } from '../pager-defaults';

const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: { 'zh-CN': ZH_CORE_MESSAGES },
  missingWarn: false,
});
const t = (key: string, params?: Record<string, unknown>) =>
  i18n.global.t(key, params ?? {}) as string;

describe('grid 全局分页配置（统一分页交互）', () => {
  it('包含总条数、总页数与快速跳页', () => {
    const layouts = DEFAULT_PAGER_CONFIG.layouts ?? [];

    expect(layouts).toContain('Total');
    expect(layouts).toContain('PageCount');
    expect(layouts).toContain('FullJump');
  });

  it('总页数与跳页位于页码导航之后', () => {
    const layouts = DEFAULT_PAGER_CONFIG.layouts ?? [];
    const navEnd = Math.max(
      layouts.lastIndexOf('NextJump'),
      layouts.lastIndexOf('End'),
    );

    expect(layouts.indexOf('PageCount')).toBeGreaterThan(navEnd);
    expect(layouts.indexOf('FullJump')).toBeGreaterThan(
      layouts.indexOf('PageCount'),
    );
  });

  it('总页数插槽使用注入的翻译函数渲染「共 N 页」', () => {
    const pageCountSlot = createPageCountSlot(t);

    expect(pageCountSlot({ pageCount: 366 })).toBe('共 366 页');
  });

  it('总页数插槽缺省翻译时随语言切换', () => {
    const enI18n = createI18n({
      legacy: false,
      locale: 'en-US',
      messages: {
        'en-US': { ui: { pager: { totalPages: 'Total {page} pages' } } },
      },
      missingWarn: false,
    });
    const slot = createPageCountSlot(
      (key, params) => enI18n.global.t(key, params ?? {}) as string,
    );

    expect(slot({ pageCount: 12 })).toBe('Total 12 pages');
  });
});
