import { describe, expect, it } from 'vitest';

import {
  BUSINESS_FORM_MANIFEST,
  findBusinessFormManifest,
} from '../business-form-manifest.js';

describe('业务表单路由共享清单', () => {
  it('规范化路由可命中清单条目', () => {
    const entry = findBusinessFormManifest('/workflow/leave');
    expect(entry?.route).toBe('/workflow/leave');
    expect(entry?.titleKey).toContain('leave');
  });

  it('裸相对路径归一后同样命中', () => {
    expect(findBusinessFormManifest('workflow/leave')?.route).toBe(
      '/workflow/leave',
    );
  });

  it('发起页路由是独立登记键', () => {
    expect(findBusinessFormManifest('/workflow/leave/start')?.route).toBe(
      '/workflow/leave/start',
    );
  });

  it('未登记与非法路径返回 undefined', () => {
    expect(findBusinessFormManifest('/workflow/unknown')).toBeUndefined();
    expect(
      findBusinessFormManifest('https://evil.example/leave'),
    ).toBeUndefined();
    expect(findBusinessFormManifest(undefined)).toBeUndefined();
  });

  it('清单内路由均已归一为绝对路径', () => {
    for (const entry of BUSINESS_FORM_MANIFEST) {
      expect(entry.route.startsWith('/')).toBe(true);
    }
  });
});
