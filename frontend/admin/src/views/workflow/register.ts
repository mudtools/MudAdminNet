import { defineAsyncComponent, markRaw } from 'vue';

/**
 * 这里定义流程描述组件
 */

const LeaveDescription = defineAsyncComponent(
  () => import('@/views/workflow/leave/leave-description.vue'),
);

/**
 * key 为流程定义/节点配置的 formPath，value 为要显示的组件。
 *
 * 约定：key = **业务页面真实路由路径**（由菜单种子拼出，见 router/access.ts 的路径拼接规则）。
 * 请假页菜单为 工作流(workflow) / 请假申请(leave)，故路由是 `/workflow/leave`；写成
 * `/workflow/leave/index` 会让「重新编辑」跳转到不存在的地址。
 *
 * 业务表单「重新编辑」统一携带 `?businessId=<实例 businessId>`；业务页面自行解析该值
 * （请假示例的 businessId 形如 `leave:{id}`，见 leave/route-query.ts）。
 */
export const flowComponentsMap = {
  /**
   * 请假申请 详情
   */
  '/workflow/leave': markRaw(LeaveDescription),
};

export type FlowComponentsMapMapKey = keyof typeof flowComponentsMap;
