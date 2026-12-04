import { defineAsyncComponent, markRaw } from 'vue';

import { createBusinessFormRegistry } from '@mud/workflow/core';

/**
 * 流程描述组件注册表。
 *
 * 请假示例的描述组件已下沉到 `@mud/workflow/views`（依赖注入的 `WorkflowApiResolver`，
 * 由 `app.vue` 的 `WorkflowProvider` 提供），admin 不再保留本地实现。
 */

const LeaveDescription = defineAsyncComponent(async () => {
  const views = await import('@mud/workflow/views');
  return views.LeaveDescription;
});

/**
 * key 为流程定义/节点配置的 formPath，value 为要显示的组件。
 *
 * 约定：key = **业务页面真实路由路径**（由菜单种子拼出，见 router/access.ts 的路径拼接规则）。
 * 请假示例的详情路由是 `/workflow/leave`、发起路由是 `/workflow/leave/start`，两者共用同一描述组件；
 * 写成 `/workflow/leave/index` 会让「重新编辑」跳转到不存在的地址。
 *
 * 业务表单「重新编辑」统一携带 `?businessId=<实例 businessId>`，由业务页面自行解析。
 */
export const flowComponentsMap = createBusinessFormRegistry({
  /**
   * 请假申请 详情
   */
  '/workflow/leave': markRaw(LeaveDescription),
  /**
   * 请假申请 发起
   */
  '/workflow/leave/start': markRaw(LeaveDescription),
});
