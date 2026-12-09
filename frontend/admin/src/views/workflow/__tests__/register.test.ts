import { BUSINESS_FORM_MANIFEST } from '@mud/workflow/core';
import { describe, expect, it } from 'vitest';

import { flowComponentsMap } from '../register';

/**
 * I4 门禁：运行端注册键必须来自共享清单，且不得出现清单外键
 * （新增业务表单时必须先登记清单，否则设计器 route 预检与运行端注册会脱节）。
 */
describe('admin 业务表单注册键', () => {
  it('注册键集合与共享清单完全一致', () => {
    expect([...flowComponentsMap.keys()]).toEqual(
      BUSINESS_FORM_MANIFEST.map((entry) => entry.route),
    );
  });

  it('每个清单路由都能取到描述组件', () => {
    for (const entry of BUSINESS_FORM_MANIFEST) {
      expect(flowComponentsMap.get(entry.route)).toBeTruthy();
    }
  });
});
