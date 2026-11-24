import type { CSSProperties } from 'vue';

/**
 * 业务表单统一标签列配置：标签显示在字段左侧，默认宽度 100px。
 * 超长标签的表单可传更大宽度覆盖，如 formLabelCol(140)。
 */
export function formLabelCol(width = 100): { style: CSSProperties } {
  return { style: { width: `${width}px` } };
}

export const FORM_LABEL_COL = formLabelCol();
