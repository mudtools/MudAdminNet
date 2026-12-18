/**
 * 定义发布状态（对应 flow_definition.is_publish，与后端 WorkflowPublishStatus 对齐）
 */
export const PublishStatusEnum = {
  Published: 1,
  Unpublished: 0,
  Expired: 9,
} as const;

/**
 * 版本展示：库内为整数字符串，界面统一显示为 V{n}.0
 * @param version 库内版本号
 * @returns 展示文本
 */
export function formatDefinitionVersion(version?: null | string): string {
  return version ? `V${version}.0` : '';
}
