import type { RouteMenu } from '@mud/contracts';

import {
  isMappedComponent,
  mapWorkspaceEntries,
  resolveMobileDeepLinkPath,
} from '@/workspace/entries';
import { describe, expect, it, vi } from 'vitest';

function menu(partial: Partial<RouteMenu> & { path: string }): RouteMenu {
  return { children: [], ...partial };
}

describe('APP 首页入口目录', () => {
  it('只映射已登记的 Mobile 菜单，并按待办/已办/抄送生成入口', () => {
    const routers: RouteMenu[] = [
      menu({
        children: [
          menu({
            component: 'workflow/task/taskWaiting',
            meta: { title: '我的待办' },
            mobile: true,
            path: 'taskWaiting',
          }),
          menu({
            component: 'workflow/task/taskFinish',
            meta: { title: '我的已办' },
            mobile: true,
            path: 'taskFinish',
          }),
          menu({
            component: 'workflow/task/taskCopyList',
            meta: { title: '我的抄送' },
            mobile: true,
            path: 'taskCopyList',
          }),
        ],
        component: 'Layout',
        domain: 'biz',
        mobile: true,
        path: '/task',
      }),
    ];

    const entries = mapWorkspaceEntries(routers);

    expect(entries.map((entry) => entry.title)).toEqual([
      '我的待办',
      '我的已办',
      '我的抄送',
    ]);
    expect(entries.map((entry) => entry.to)).toEqual([
      { name: 'tasks', params: { kind: 'wait' } },
      { name: 'tasks', params: { kind: 'done' } },
      { name: 'tasks', params: { kind: 'copy' } },
    ]);
  });

  it('发起流程映射到已发布的 APP 平台页', () => {
    const entries = mapWorkspaceEntries([
      menu({
        component: 'workflow/start/index',
        meta: { title: '发起流程' },
        mobile: true,
        path: 'start',
      }),
    ]);

    expect(entries).toEqual([
      {
        color: '#1989fa',
        icon: 'plus-o',
        title: '发起流程',
        to: { name: 'start' },
      },
    ]);
    expect(isMappedComponent('workflow/start/index')).toBe(true);
  });

  it('文档中心（业务域菜单 document/list/index）映射到 /documents 页面', () => {
    const entries = mapWorkspaceEntries([
      menu({
        component: 'document/list/index',
        meta: { title: '我的文档' },
        mobile: true,
        path: 'mine',
      }),
    ]);

    expect(entries).toEqual([
      {
        color: '#1989fa',
        icon: 'description-o',
        title: '我的文档',
        to: { name: 'documents' },
      },
    ]);
    expect(isMappedComponent('document/list/index')).toBe(true);
  });

  it('AI 对话（业务域菜单 ai/dialog/index）映射到 /ai 页面', () => {
    const entries = mapWorkspaceEntries([
      menu({
        component: 'ai/dialog/index',
        meta: { title: 'AI 对话' },
        mobile: true,
        path: 'ai',
      }),
    ]);

    expect(entries).toEqual([
      {
        color: '#7c3aed',
        icon: 'chat-o',
        title: 'AI 对话',
        to: { name: 'ai' },
      },
    ]);
    expect(isMappedComponent('ai/dialog/index')).toBe(true);
  });

  it('未映射的 Mobile 菜单不进宫格但会告警', () => {
    const warn = vi.fn();
    const entries = mapWorkspaceEntries(
      [
        menu({
          component: 'workflow/task/myDocument',
          meta: { title: '我发起的' },
          mobile: true,
          path: 'myDocument',
        }),
      ],
      warn,
    );

    expect(entries).toHaveLength(0);
    expect(warn).toHaveBeenCalledWith(
      'APP 入口未映射组件：workflow/task/myDocument',
    );
    expect(isMappedComponent('workflow/task/myDocument')).toBe(false);
  });

  it('非 Mobile 菜单即使组件已登记也不进宫格', () => {
    const entries = mapWorkspaceEntries([
      menu({
        component: 'workflow/task/taskWaiting',
        mobile: false,
        path: 'taskWaiting',
      }),
    ]);

    expect(entries).toHaveLength(0);
  });

  it('多个菜单指向同一页面时只保留一个入口', () => {
    const entries = mapWorkspaceEntries([
      menu({
        component: 'workflow/task/taskWaiting',
        meta: { title: '待办A' },
        mobile: true,
        path: 'a',
      }),
      menu({
        component: 'workflow/task/taskWaiting',
        meta: { title: '待办B' },
        mobile: true,
        path: 'b',
      }),
    ]);

    expect(entries).toHaveLength(1);
    expect(entries[0]?.title).toBe('待办A');
  });

  it('授权为空时不产生任何入口', () => {
    expect(mapWorkspaceEntries([])).toEqual([]);
  });
});

describe('APP 深链白名单（与入口表同源）', () => {
  it('PC 菜单路径别名解析到入口表登记的 APP 页面', () => {
    expect(resolveMobileDeepLinkPath('/workflow/task/taskWaiting')).toBe(
      '/tasks/wait',
    );
    expect(resolveMobileDeepLinkPath('/workflow/task/taskFinish')).toBe(
      '/tasks/done',
    );
    expect(resolveMobileDeepLinkPath('/ai/dialog/index')).toBe('/ai');
  });

  it('入口表登记的页面路径本身可直达，任务页含详情段', () => {
    expect(resolveMobileDeepLinkPath('/ai')).toBe('/ai');
    expect(resolveMobileDeepLinkPath('/start')).toBe('/start');
    expect(resolveMobileDeepLinkPath('/tasks/wait')).toBe('/tasks/wait');
    expect(resolveMobileDeepLinkPath('/tasks/wait/1761400000000000001')).toBe(
      '/tasks/wait/1761400000000000001',
    );
    expect(resolveMobileDeepLinkPath('/messages')).toBe('/messages');
  });

  it('未登记深链的入口页与 PC 路由一律拒绝', () => {
    // 文档/知识库只能从首页宫格进入（推送不会产生这两个 PC 路径）
    expect(resolveMobileDeepLinkPath('/documents')).toBeUndefined();
    expect(resolveMobileDeepLinkPath('/knowledge')).toBeUndefined();
    expect(
      resolveMobileDeepLinkPath('/workflow/task/myDocument'),
    ).toBeUndefined();
    expect(resolveMobileDeepLinkPath('/system/user')).toBeUndefined();
    expect(resolveMobileDeepLinkPath('/tasks/unknown')).toBeUndefined();
  });
});
