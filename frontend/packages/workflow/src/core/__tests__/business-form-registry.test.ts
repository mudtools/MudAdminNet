import { describe, expect, it } from 'vitest';

import { createBusinessFormRegistry } from '../business-form-registry';

describe('业务表单注册表', () => {
  it('注册键归一化后按注册顺序暴露', () => {
    const registry = createBusinessFormRegistry({
      '/workflow/leave': 'leave',
      'workflow/leave/start': 'start',
    });

    expect(registry.keys()).toEqual([
      '/workflow/leave',
      '/workflow/leave/start',
    ]);
  });

  it('查找键同样归一化后命中，未注册路径返回空', () => {
    const registry = createBusinessFormRegistry({ 'workflow/leave': 'leave' });

    expect(registry.get('/workflow/leave')).toBe('leave');
    expect(registry.get('/workflow/%6c%65ave')).toBe('leave');
    expect(registry.has('workflow/leave')).toBe(true);
    expect(registry.get('/workflow/leave/start')).toBeUndefined();
    expect(registry.has('/workflow/leave/start')).toBe(false);
  });

  it('重复键（归一化后相同）直接抛错', () => {
    expect(() =>
      createBusinessFormRegistry({ '/workflow/leave': 1, 'workflow/leave': 2 }),
    ).toThrow('业务表单注册路径重复：/workflow/leave');
    expect(() =>
      createBusinessFormRegistry({
        '/workflow/leave': 1,
        '/workflow/%6c%65ave': 2,
      }),
    ).toThrow('业务表单注册路径重复：/workflow/leave');
  });

  it('拒绝不安全或空注册路径，查找时也拒绝', () => {
    expect(() => createBusinessFormRegistry({ '//evil.example': 1 })).toThrow(
      '业务表单注册路径不合法：//evil.example',
    );
    expect(() => createBusinessFormRegistry({ '': 1 })).toThrow(
      '业务表单注册路径不合法：',
    );

    const registry = createBusinessFormRegistry({ '/workflow/leave': 1 });
    expect(registry.get('https://evil.example/leave')).toBeUndefined();
    expect(registry.has('/workflow/leave#fragment')).toBe(false);
  });
});
