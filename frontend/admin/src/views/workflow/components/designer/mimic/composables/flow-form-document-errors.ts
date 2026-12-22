import type { FlowDocument } from '@mud/workflow/core';

import { parseFormRule, validateFormRule } from '@mud/workflow/core';

/**
 * 新建在线表单的文档级校验（不依赖 form-create 设计器实例）。
 * 表单页签改为按需挂载后，保存路径在页签未打开时仍需拦住缺编码/名称与非法 Schema。
 */
export function flowFormDocumentErrors(
  document: FlowDocument,
  t: (key: string, args?: Record<string, unknown>) => string,
): string[] {
  const binding = document.formBinding;
  if (!binding || binding.kind !== 'ONLINE' || binding.formId) return [];
  const design = document.formDesign;
  const schema = design?.schema;
  if (!schema) return [];
  let rule;
  try {
    rule =
      typeof schema === 'object'
        ? parseFormRule(JSON.stringify(schema))
        : parseFormRule(schema);
  } catch {
    // 父级字段目录会展示 Schema 解析错误并阻断保存，此处不重复报错。
    return [];
  }
  const errors = validateFormRule(rule);
  if (errors.length > 0) return errors;
  if (!design.formCode?.trim()) {
    return [t('pages.workflow.mimic.formDesign.newFormCodeRequired')];
  }
  if (!design.formName?.trim()) {
    return [t('pages.workflow.mimic.formDesign.newFormNameRequired')];
  }
  return [];
}
