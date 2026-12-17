import type { FlowDocument, FlowIssue } from '../types.js';
import type { ValidateDocumentOptions } from './context.js';

import { ValidationContext } from './context.js';
import { validateDefinition } from './definition-validator.js';
import { validateNodes } from './node-validator.js';

export type { ValidateDocumentOptions } from './context.js';

/**
 * 前端结构与业务规则校验（与后端 FlowDefinitionRules 对齐）。
 * 按固定阶段执行：定义级 → 字段目录索引 → 节点遍历；各阶段只读写 ValidationContext。
 */
export function validateDocument(
  document: FlowDocument,
  options: ValidateDocumentOptions = {},
): FlowIssue[] {
  const context = new ValidationContext(document, options);
  validateDefinition(context);
  context.indexFieldDescriptors();
  validateNodes(context);
  return context.issues;
}
