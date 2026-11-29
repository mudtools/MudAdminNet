/** 结构化表单绑定工具；类型唯一定义在 @mud/contracts/workflow。 */
import type {
  WorkflowBusinessFormDescriptor,
  WorkflowFormBinding,
} from '@mud/contracts/workflow';

import { validateFieldDescriptor } from './form-field-descriptor.js';

export type { WorkflowFormBinding } from '@mud/contracts/workflow';

export function validateFormBinding(value: unknown): null | string {
  // 后端全局 JSON 忽略 null，无表单绑定的属性会被整个省略。
  if (value === null || value === undefined) return null;
  if (!value || typeof value !== 'object' || Array.isArray(value))
    return '表单绑定格式非法';
  const binding = value as Record<string, unknown>;
  const keys = Object.keys(binding);
  if (
    keys.some(
      (key) => !['formId', 'formVersionId', 'kind', 'route'].includes(key),
    )
  ) {
    return '表单绑定包含不支持的属性';
  }
  const text = (key: string) => {
    const item = binding[key];
    if (item === undefined) return '';
    return typeof item === 'string' ? item.trim() : null;
  };
  const formId = text('formId');
  const formVersionId = text('formVersionId');
  const route = text('route');
  if (formId === null || formVersionId === null || route === null) {
    return '表单标识与业务路由必须是字符串';
  }
  if (binding.kind === 'NONE') {
    return formId || formVersionId || route
      ? '无表单绑定不能包含表单标识或业务路由'
      : null;
  }
  if (binding.kind === 'ONLINE') {
    if (!formId || !formVersionId) {
      return '在线表单绑定必须同时指定 formId 与 formVersionId';
    }
    return route ? '在线表单绑定不能包含业务路由' : null;
  }
  if (binding.kind === 'BUSINESS') {
    if (!route) return '业务表单绑定必须指定 route';
    return formId || formVersionId ? '业务表单绑定不能包含在线表单标识' : null;
  }
  return '表单绑定 kind 仅支持 NONE/ONLINE/BUSINESS';
}

export function normalizeFormBinding(value: unknown): {
  binding: null | WorkflowFormBinding;
  error: null | string;
} {
  const error = validateFormBinding(value);
  if (error) return { binding: null, error };
  if (value === null || value === undefined)
    return { binding: null, error: null };
  const source = value as WorkflowFormBinding;
  if (source.kind === 'NONE') return { binding: null, error: null };
  if (source.kind === 'ONLINE') {
    return {
      binding: {
        formId: source.formId?.trim() ?? '',
        formVersionId: source.formVersionId?.trim() ?? '',
        kind: 'ONLINE',
      },
      error: null,
    };
  }
  return {
    binding: { kind: 'BUSINESS', route: source.route?.trim() ?? '' },
    error: null,
  };
}

export function formBindingSummary(
  binding?: null | WorkflowFormBinding,
): string {
  if (!binding || binding.kind === 'NONE') return '无表单';
  if (binding.kind === 'BUSINESS') return `业务表单：${binding.route}`;
  return `在线表单：${binding.formId} / ${binding.formVersionId}`;
}

/** 校验开始节点 ext 中的业务描述符快照，不引入额外版本机制。 */
export function validateBusinessFormDescriptor(
  value: unknown,
  expectedRoute?: string,
): null | string {
  if (!value || typeof value !== 'object' || Array.isArray(value)) {
    return '业务表单描述符必须是对象';
  }
  const descriptor = value as Record<string, unknown>;
  const keys = Object.keys(descriptor);
  if (
    keys.some(
      (key) => !['engine', 'fields', 'route', 'schemaVersion'].includes(key),
    )
  ) {
    return '业务表单描述符包含不支持的属性';
  }
  if (descriptor.schemaVersion !== 1) {
    return '业务表单描述符 schemaVersion 必须为 1';
  }
  if (descriptor.engine !== 'business-descriptor') {
    return '业务表单描述符 engine 必须为 business-descriptor';
  }
  if (typeof descriptor.route !== 'string' || !descriptor.route.trim()) {
    return '业务表单描述符必须指定 route';
  }
  const route = descriptor.route.trim();
  if (expectedRoute !== undefined && route !== expectedRoute.trim()) {
    return '业务表单描述符 route 与流程绑定不一致';
  }
  if (!Array.isArray(descriptor.fields)) {
    return '业务表单描述符 fields 必须是数组';
  }
  const fields = new Set<string>();
  const paths = new Set<string>();
  for (const [index, field] of descriptor.fields.entries()) {
    const error = validateFieldDescriptor(field);
    if (error) return `业务表单描述符第 ${index + 1} 个字段错误：${error}`;
    const item = field as NonNullable<
      WorkflowBusinessFormDescriptor['fields'][number]
    >;
    if (fields.has(item.field)) return `业务表单描述符字段重复：${item.field}`;
    if (paths.has(item.path)) return `业务表单描述符字段路径重复：${item.path}`;
    fields.add(item.field);
    paths.add(item.path);
  }
  return null;
}
