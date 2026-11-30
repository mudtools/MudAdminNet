import { createMemoryHistory, createRouter } from 'vue-router';

import {
  normalizeBusinessFormPath,
  openBusinessForm,
} from '@mud/workflow/core';
import { describe, expect, it } from 'vitest';

const component = { render: () => null };

function createTestRouter() {
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      {
        component,
        meta: { domain: 'biz' },
        name: 'BizLeave',
        path: '/workflow/leave',
      },
      { component, name: 'FallbackNotFound', path: '/:path(.*)*' },
    ],
  });
}

describe('工作流业务表单跳转', () => {
  it('规范化相对业务路径并只携带业务主键', async () => {
    const router = createTestRouter();

    await expect(
      openBusinessForm(router, {
        businessId: 'leave:12',
        formPath: 'workflow/leave?ignored=1',
      }),
    ).resolves.toBe(true);

    expect(router.currentRoute.value.name).toBe('BizLeave');
    expect(router.currentRoute.value.path).toBe('/workflow/leave');
    expect(router.currentRoute.value.query).toEqual({ businessId: 'leave:12' });
  });

  it.each(['', '/missing', '//example.com', '/\\example.com'])(
    '拒绝无效或不存在的表单路径 %j',
    async (formPath) => {
      const router = createTestRouter();

      await expect(
        openBusinessForm(router, { businessId: 'leave:12', formPath }),
      ).resolves.toBe(false);

      expect(router.currentRoute.value.fullPath).toBe('/');
    },
  );

  it('拒绝缺少业务主键的请求', async () => {
    const router = createTestRouter();

    await expect(
      openBusinessForm(router, {
        businessId: '',
        formPath: '/workflow/leave',
      }),
    ).resolves.toBe(false);
  });

  it('路径规范化保留可信业务路由并拒绝协议相对地址与反斜杠', () => {
    expect(normalizeBusinessFormPath('workflow/leave')).toBe('/workflow/leave');
    expect(normalizeBusinessFormPath('//example.com')).toBeNull();
    expect(normalizeBusinessFormPath('/\\example.com')).toBeNull();
  });
});
