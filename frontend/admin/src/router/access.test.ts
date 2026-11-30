import type { Menu } from '@/api/core/menu';

import { describe, expect, it } from 'vitest';

import { backMenuToVbenMenu } from './access';
import { componentViews } from './component-views';

describe('backMenuToVbenMenu', () => {
  it('保留正式菜单域、应用归属与移动端标记', () => {
    const menu: Menu = {
      businessAppId: '1761400000000020001',
      children: [],
      component: 'workflow/task/index',
      domain: 'biz',
      hidden: false,
      meta: {
        icon: 'lucide:menu',
        noCache: false,
        title: '待办',
      },
      mobile: true,
      name: 'WorkflowTask',
      path: 'task',
    };

    const [route] = backMenuToVbenMenu([menu]);

    expect(route?.component).toBe('workflow/task/index');
    expect(route?.meta).toMatchObject({
      businessAppId: '1761400000000020001',
      domain: 'biz',
      mobile: true,
      title: '待办',
    });
  });

  it('AI 知识库与 MCP 菜单应映射到正式页面', () => {
    expect(componentViews).toHaveProperty('system/ai-knowledge/index.vue');
    expect(componentViews).toHaveProperty('ai/mcp-server/index.vue');
  });

  it('管理端视图注册表不得包含个人业务办理页', () => {
    expect(componentViews).toHaveProperty('workflow/task/allTaskWaiting.vue');
    for (const component of [
      'workflow/leave/index.vue',
      'workflow/start/index.vue',
      'workflow/task/myDocument.vue',
      'workflow/task/taskWaiting.vue',
      'workflow/task/taskFinish.vue',
      'workflow/task/taskCopyList.vue',
    ]) {
      expect(componentViews).not.toHaveProperty(component);
    }
  });
});
