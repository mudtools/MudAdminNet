import type { Component } from 'vue';

import { defineAsyncComponent, markRaw } from 'vue';

import {
  BUSINESS_FORM_MANIFEST,
  createBusinessFormRegistry,
} from '@mud/workflow/core';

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
 * 注册键唯一来源是共享清单 `BUSINESS_FORM_MANIFEST`（I4：注册键 ⊆ 清单，
 * 由 admin/home 两处 register 测试门禁锁定）；请假示例的详情路由是
 * `/workflow/leave`、发起路由是 `/workflow/leave/start`，两者共用同一描述组件。
 *
 * 业务表单「重新编辑」统一携带 `?businessId=<实例 businessId>`，由业务页面自行解析。
 */
function registryEntries(): Record<string, Component> {
  return Object.fromEntries(
    BUSINESS_FORM_MANIFEST.map((entry) => [
      entry.route,
      markRaw(LeaveDescription),
    ]),
  );
}

export const flowComponentsMap = createBusinessFormRegistry(registryEntries());
