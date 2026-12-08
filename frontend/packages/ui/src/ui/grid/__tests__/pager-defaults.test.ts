import { describe, expect, it } from 'vitest';

import { DEFAULT_PAGER_CONFIG } from '../pager-defaults';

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

  it('总页数渲染为中文文案「共 N 页」', () => {
    const pageCountSlot = DEFAULT_PAGER_CONFIG.slots?.pageCount;

    expect(typeof pageCountSlot).toBe('function');
    expect(
      (pageCountSlot as (params: { pageCount: number }) => string)({
        pageCount: 366,
      }),
    ).toBe('共 366 页');
  });
});
