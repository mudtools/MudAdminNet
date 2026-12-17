/** 字段提取：从 rule 树派生工作流字段描述符，路径用 parent.child。 */

import type { FormFieldMeta, FormRuleSchema } from './types.js';

import { deriveFieldDescriptor } from '../form-field-descriptor.js';
import { subRulesOf } from './tree.js';

/** 递归 children 与子表单 props.rule，布局容器继承当前累积路径。 */
export function extractFormFields(schema: FormRuleSchema): FormFieldMeta[] {
  const result: FormFieldMeta[] = [];
  const walk = (nodes: any[], parent?: string, insideSubForm = false) => {
    if (!Array.isArray(nodes)) {
      return;
    }
    for (const node of nodes) {
      if (!node || typeof node !== 'object' || Array.isArray(node)) {
        continue;
      }
      const path =
        typeof node.field === 'string'
          ? parent
            ? `${parent}.${node.field}`
            : node.field
          : parent;
      if (typeof node.field === 'string') {
        result.push(
          deriveFieldDescriptor(
            {
              field: node.field,
              options: node.options,
              path,
              props:
                node.props &&
                typeof node.props === 'object' &&
                !Array.isArray(node.props)
                  ? node.props
                  : {},
              title: typeof node.title === 'string' ? node.title : node.field,
              type: typeof node.type === 'string' ? node.type : 'input',
            },
            { insideSubForm },
          ),
        );
      }
      if (Array.isArray(node.children)) {
        walk(node.children, path, insideSubForm);
      }
      const subRules = subRulesOf(node);
      if (subRules) {
        walk(subRules, path, true);
      }
    }
  };
  walk(schema.rule ?? []);
  return result;
}
