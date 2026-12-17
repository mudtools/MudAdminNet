/** 表单数据：初始值、零值、提交路径读取与公式重算。 */

import type { StartFormControl, StartFormNode } from './types.js';

import { applyFormulaValues } from '@mud/workflow/core';

export { readPath } from '@mud/workflow/core';

function emptyValue(control: StartFormControl, multiple: boolean): unknown {
  if (multiple) return [];
  switch (control) {
    case 'multi':
      return [];
    case 'number':
    case 'rate':
    case 'slider':
      return null;
    case 'switch':
      return false;
    default:
      return '';
  }
}

/** 按节点树生成初始数据（默认值优先，缺失时给控件的零值）。 */
export function createStartFormData(
  nodes: StartFormNode[],
): Record<string, unknown> {
  const data: Record<string, unknown> = {};
  for (const node of nodes) {
    if (node.kind === 'display' || !node.field) continue;
    if (node.kind === 'container') {
      data[node.field] = createStartFormData(node.children ?? []);
      continue;
    }
    if (node.kind === 'rows') {
      data[node.field] = [];
      continue;
    }
    data[node.field] =
      node.defaultValue === undefined
        ? emptyValue(node.control, node.multiple)
        : node.defaultValue;
  }
  return data;
}

/** 子表单新增一行时的初始数据。 */
export function createStartFormRow(node: StartFormNode): unknown {
  return createStartFormData(node.children ?? []);
}

/** 公式重算：前端只影响交互体验，服务端发起时会按同一表达式再算一次。 */
export function applyStartFormFormulas(
  rule: unknown[],
  data: Record<string, unknown>,
): { changed: boolean; values: Record<string, unknown> } {
  return applyFormulaValues(rule as any[], data as Record<string, any>);
}
