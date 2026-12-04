import type { ComponentRecordType } from '@mud/shell/router';

/**
 * 业务端显式视图注册表（替代 `import.meta.glob`）。
 *
 * 为什么必须显式：glob 会把任何新增文件自动暴露成可路由页面，菜单 component 写错时
 * 也不会报错，而是静默回退成 404 页；显式表让「后端种子菜单」与「前端可渲染页面」
 * 形成可测试的对照关系（见 `component-views.test.ts`）。
 *
 * key 必须带 `.vue`：`generateRoutesByBackend` 会把 pageMap 的 key 归一化为
 * `/xxx/yyy.vue` 再与菜单 component 比对（菜单里是 `workflow/task/taskWaiting`），
 * 少后缀会匹配不到而回退成 NotFoundComponent（表现为路由能进但整页 404）。
 *
 * 新增业务菜单时：先在后端种子声明 component，再在这里登记同名 key。
 */
export const componentViews: ComponentRecordType = {
  'ai/dialog/index.vue': () => import('@/views/ai/dialog/index.vue'),
  'ai/knowledge/index.vue': () => import('@/views/ai/knowledge/index.vue'),
  'document/favorite/index.vue': () =>
    import('@/views/document/favorite/index.vue'),
  'document/list/index.vue': () => import('@/views/document/list/index.vue'),
  'document/recent/index.vue': () =>
    import('@/views/document/recent/index.vue'),
  'document/recycle/index.vue': () =>
    import('@/views/document/recycle/index.vue'),
  'document/shared/index.vue': () =>
    import('@/views/document/shared/index.vue'),
  // 发起中心在共享包里，业务端只做路径映射
  'workflow/start/index.vue': async () =>
    (await import('@mud/workflow/views')).FlowStartCenter,
  'workflow/task/myDocument.vue': () =>
    import('@/views/workflow/task/myDocument.vue'),
  'workflow/task/taskCopyList.vue': () =>
    import('@/views/workflow/task/taskCopyList.vue'),
  'workflow/task/taskFinish.vue': () =>
    import('@/views/workflow/task/taskFinish.vue'),
  'workflow/task/taskWaiting.vue': () =>
    import('@/views/workflow/task/taskWaiting.vue'),
};
