/**
 * 定义发布状态（对应 flow_definition.is_publish，与后端 WorkflowPublishStatus 对齐）
 */
export const PublishStatusEnum = {
  Published: 1,
  Unpublished: 0,
  Expired: 9,
} as const;

export const activityStatusOptions = [
  {
    label: 'pages.workflow.processDefinition.active',
    value: 1,
    color: 'success',
    enumName: 'Active',
  },
  {
    label: 'pages.workflow.processDefinition.suspend',
    value: 0,
    color: 'error',
    enumName: 'Suspended',
  },
] as const;

export const ActivityStatusEnum = {
  Active: 1,
  Suspended: 0,
};

export const publishStatusOptions = [
  {
    label: 'pages.workflow.processDefinition.published',
    value: PublishStatusEnum.Published,
    color: 'success',
  },
  {
    label: 'pages.workflow.processDefinition.unpublished',
    value: PublishStatusEnum.Unpublished,
    color: 'warning',
  },
  {
    label: 'pages.workflow.processDefinition.invalid',
    value: PublishStatusEnum.Expired,
    color: 'error',
  },
];

/**
 * 版本展示：库内为整数字符串，界面统一显示为 V{n}.0
 * @param version 库内版本号
 * @returns 展示文本
 */
export function formatDefinitionVersion(version?: null | string): string {
  return version ? `V${version}.0` : '';
}
