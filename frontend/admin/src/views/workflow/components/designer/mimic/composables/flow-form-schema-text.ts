import type { WorkflowFormDesign } from '@mud/contracts/workflow';
import type { FlowDocument } from '@mud/workflow/core';

import { parseFormRule, stringifyFormRule } from '@mud/workflow/core';

/** 雪花 ID 保持字符串精度；非数字历史标识退回自然顺序。 */
export function parseDesignSchema(value: WorkflowFormDesign['schema']) {
  return parseFormRule(
    value && typeof value === 'object' ? JSON.stringify(value) : value,
  );
}

/** 表单设计结构的规范化文本：保存载荷、基线比对与发布哈希共用同一口径。 */
export function currentFormSchemaText(document: FlowDocument): string {
  const schema = document.formDesign?.schema;
  if (!schema) return '';
  try {
    return stringifyFormRule(parseDesignSchema(schema));
  } catch {
    return typeof schema === 'string' ? schema : JSON.stringify(schema);
  }
}
