import type { Menu } from '@/api/core/menu';

import { describe, expect, it } from 'vitest';

import { backMenuToVbenMenu } from './access';
import { componentViews } from './component-views';

describe('backMenuToVbenMenu', () => {
  it('保留正式菜单域与路由元数据', () => {
    const menu: Menu = {
      children: [],
      component: 'system/user/index',
      domain: 'admin',
      hidden: false,
      meta: {
        icon: 'lucide:menu',
        noCache: false,
        title: '用户管理',
      },
      mobile: false,
      name: 'SystemUser',
      path: 'user',
    };

    const [route] = backMenuToVbenMenu([menu]);

    expect(route?.component).toBe('system/user/index');
    expect(route?.meta).toMatchObject({
      domain: 'admin',
      mobile: false,
      title: '用户管理',
    });
  });

  it('业务域菜单不得进入管理端路由表', () => {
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

    expect(backMenuToVbenMenu([menu])).toHaveLength(0);
  });

  it('业务域子菜单同样被裁剪（递归生效）', () => {
    const parent: Menu = {
      children: [
        {
          children: [],
          component: 'workflow/task/index',
          domain: 'biz',
          hidden: false,
          meta: { icon: '', noCache: false, title: '待办' },
          name: 'WorkflowTask',
          path: 'task',
        },
      ],
      component: 'Layout',
      domain: 'admin',
      hidden: false,
      meta: { icon: '', noCache: false, title: '工作流' },
      name: 'Workflow',
      path: 'workflow',
    };

    const [route] = backMenuToVbenMenu([parent]);

    expect(route?.children).toEqual([]);
  });

  it('安装相关菜单必须注册可加载视图', () => {
    expect(componentViews).toHaveProperty('ai-knowledge/library/index.vue');
    expect(componentViews).toHaveProperty('system/module-seed/index.vue');
  });

  it('AI 知识库、MCP 与 AI 记忆菜单应映射到正式页面', () => {
    expect(componentViews).toHaveProperty('ai-knowledge/library/index.vue');
    expect(componentViews).toHaveProperty('ai/mcp-server/index.vue');
    expect(componentViews).toHaveProperty('ai/memory/index.vue');
  });

  it('AI 用量与额度页面已注册视图', () => {
    // 与 InstallSeedData 的菜单 component 字段一一对应，漏注册会让菜单渲染成 404。
    expect(componentViews).toHaveProperty('ai/usage/index.vue');
    expect(componentViews).toHaveProperty('ai/quota/index.vue');
  });

  it('AI 自动任务与运行记录中心均已注册视图', () => {
    // 与 InstallSeedData 的菜单 component 字段一一对应，漏注册会让菜单渲染成 404。
    expect(componentViews).toHaveProperty('ai/auto-task/index.vue');
    expect(componentViews).toHaveProperty('ai/run-records/index.vue');
  });

  it('调度中心一级目录四个独立页面均已注册视图', () => {
    // 与 InstallSeedData 的菜单 component 字段一一对应，漏注册会让菜单渲染成 404。
    expect(componentViews).toHaveProperty(
      'monitor/scheduler/overview/index.vue',
    );
    expect(componentViews).toHaveProperty('monitor/scheduler/jobs/index.vue');
    expect(componentViews).toHaveProperty('monitor/scheduler/logs/index.vue');
    expect(componentViews).toHaveProperty(
      'monitor/scheduler/instances/index.vue',
    );
    // 页内 Tab 承载多功能的旧调度中心页已移除。
    expect(componentViews).not.toHaveProperty('monitor/scheduler/index.vue');
  });

  it('AI 知识库一级目录的三个子页与 AI 技能页均已注册视图', () => {
    // 与 InstallSeedData 的菜单 component 字段一一对应，漏注册会让菜单渲染成 404。
    expect(componentViews).toHaveProperty('ai-knowledge/library/index.vue');
    expect(componentViews).toHaveProperty('ai-knowledge/documents/index.vue');
    expect(componentViews).toHaveProperty('ai-knowledge/retrieval/index.vue');
    expect(componentViews).toHaveProperty('ai/skill/index.vue');
    // 一级化后不再存在挂在「系统管理」下的旧知识库页。
    expect(componentViews).not.toHaveProperty('system/ai-knowledge/index.vue');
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

  it('智能体编辑页路由应以路径作为标签键，避免视图切换新开标签', () => {
    const menu: Menu = {
      children: [],
      component: 'ai/agent/edit',
      domain: 'admin',
      hidden: true,
      meta: {
        icon: 'lucide:brain-circuit',
        noCache: false,
        title: '编辑智能体',
      },
      mobile: false,
      name: 'AiAgentEdit',
      path: 'agent-edit/index/:agentId',
    };

    const [route] = backMenuToVbenMenu([menu], '/ai');

    expect(route?.meta).toMatchObject({ fullPathKey: false });
    expect(componentViews).toHaveProperty('ai/agent/edit.vue');
  });
});
