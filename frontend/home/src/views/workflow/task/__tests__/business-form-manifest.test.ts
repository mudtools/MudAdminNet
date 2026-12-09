import { BUSINESS_FORM_MANIFEST } from '@mud/workflow/core';
import { describe, expect, it, vi } from 'vitest';

import { ACCESS_GATED_ROUTES, businessForms } from '../business-form-registry';

vi.mock('@mud/workflow/views', () => ({
  LeaveDescription: { name: 'LeaveDescription' },
}));

/**
 * I4 门禁：运行端注册键必须来自共享清单，且不得出现清单外键
 * （新增业务表单时必须先登记清单，否则设计器 route 预检与运行端注册会脱节）。
 */
describe('home 业务表单注册键', () => {
  it('注册键集合与共享清单完全一致', () => {
    expect([...businessForms.keys()]).toEqual(
      BUSINESS_FORM_MANIFEST.map((entry) => entry.route),
    );
  });

  it('权限拦截路由均为已登记清单路由', () => {
    const manifestRoutes = BUSINESS_FORM_MANIFEST.map((entry) => entry.route);
    for (const route of ACCESS_GATED_ROUTES) {
      expect(manifestRoutes).toContain(route);
    }
  });
});
