/** 结构化表单绑定工具；类型唯一定义在 @mud/contracts/workflow。 */
import type {
  WorkflowBusinessFormDescriptor,
  WorkflowBusinessFormDescriptorInput,
  WorkflowBusinessFormFieldDescriptor,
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

/** 编辑态白名单不含 route：route 的唯一真源是 formBinding，粘贴整份快照会被拒绝。 */
const INPUT_DESCRIPTOR_KEYS = ['engine', 'fields', 'schemaVersion'];
/** 存储态兼容旧数据，保留 route 并校验其与绑定一致。 */
const STORED_DESCRIPTOR_KEYS = ['engine', 'fields', 'route', 'schemaVersion'];

function readBusinessFormDescriptor(
  value: unknown,
  allowedKeys: readonly string[],
): { descriptor: null | Record<string, unknown>; error: null | string } {
  if (!value || typeof value !== 'object' || Array.isArray(value)) {
    return { descriptor: null, error: '业务表单描述符必须是对象' };
  }
  const descriptor = value as Record<string, unknown>;
  if (Object.keys(descriptor).some((key) => !allowedKeys.includes(key))) {
    return { descriptor: null, error: '业务表单描述符包含不支持的属性' };
  }
  if (descriptor.schemaVersion !== 1) {
    return { descriptor: null, error: '业务表单描述符 schemaVersion 必须为 1' };
  }
  if (descriptor.engine !== 'business-descriptor') {
    return {
      descriptor: null,
      error: '业务表单描述符 engine 必须为 business-descriptor',
    };
  }
  if (!Array.isArray(descriptor.fields)) {
    return { descriptor: null, error: '业务表单描述符 fields 必须是数组' };
  }
  const fields = new Set<string>();
  const paths = new Set<string>();
  for (const [index, field] of descriptor.fields.entries()) {
    const error = validateFieldDescriptor(field);
    if (error) {
      return {
        descriptor: null,
        error: `业务表单描述符第 ${index + 1} 个字段错误：${error}`,
      };
    }
    const item = field as WorkflowBusinessFormFieldDescriptor;
    if (fields.has(item.field)) {
      return {
        descriptor: null,
        error: `业务表单描述符字段重复：${item.field}`,
      };
    }
    if (paths.has(item.path)) {
      return {
        descriptor: null,
        error: `业务表单描述符字段路径重复：${item.path}`,
      };
    }
    fields.add(item.field);
    paths.add(item.path);
  }
  return { descriptor, error: null };
}

/**
 * 校验编辑态输入（无 route）；字段级规则复用 validateFieldDescriptor。
 */
export function validateBusinessFormDescriptorInput(
  value: unknown,
): null | string {
  return readBusinessFormDescriptor(value, INPUT_DESCRIPTOR_KEYS).error;
}

/** 校验开始节点 ext 中的存储态快照（含 route），不引入额外版本机制。 */
export function validateBusinessFormDescriptor(
  value: unknown,
  expectedRoute?: string,
): null | string {
  const { descriptor, error } = readBusinessFormDescriptor(
    value,
    STORED_DESCRIPTOR_KEYS,
  );
  if (error) return error;
  const route = descriptor?.route;
  if (typeof route !== 'string' || !route.trim()) {
    return '业务表单描述符必须指定 route';
  }
  if (expectedRoute !== undefined && route.trim() !== expectedRoute.trim()) {
    return '业务表单描述符 route 与流程绑定不一致';
  }
  return null;
}

export interface ParsedBusinessFormDescriptor {
  descriptor: null | WorkflowBusinessFormDescriptor;
  error: null | string;
}

/**
 * 解析开始节点 ext 中的存储态快照；JSON 非法或校验失败都收敛为 error，
 * 由调用方按「提示」而非「异常」处理（消灭目录装载的 throw 死锁）。
 */
export function parseStoredBusinessDescriptor(
  value: unknown,
  expectedRoute?: string,
): ParsedBusinessFormDescriptor {
  if (value === undefined || value === null) {
    return { descriptor: null, error: null };
  }
  let parsed: unknown = value;
  if (typeof value === 'string') {
    try {
      parsed = JSON.parse(value);
    } catch {
      return { descriptor: null, error: '业务表单描述符不是合法 JSON' };
    }
  }
  const error = validateBusinessFormDescriptor(parsed, expectedRoute);
  if (error) return { descriptor: null, error };
  return { descriptor: parsed as WorkflowBusinessFormDescriptor, error: null };
}

/** 存储态快照转编辑态输入（剥离 route）；用于保存载荷与跨流程导入。 */
export function toBusinessFormDescriptorInput(
  descriptor: WorkflowBusinessFormDescriptor,
): WorkflowBusinessFormDescriptorInput {
  return {
    schemaVersion: 1,
    engine: 'business-descriptor',
    fields: descriptor.fields.map((field) => ({
      ...field,
      ...(field.options
        ? { options: field.options.map((item) => ({ ...item })) }
        : {}),
    })),
  };
}

/**
 * 清理残留的业务表单描述符（I2）：绑定已不是 BUSINESS 而快照仍在时移除；
 * 幂等返回是否发生变更。模式切换 confirm、设计器双保险 watch 共用此口径。
 */
export function clearStaleBusinessDescriptor(host: {
  formBinding?: null | WorkflowFormBinding;
  startExt?: null | Record<string, unknown>;
}): boolean {
  if (host.formBinding?.kind === 'BUSINESS') return false;
  if (!host.startExt?.BusinessFormDescriptor) return false;
  host.startExt = { ...host.startExt, BusinessFormDescriptor: undefined };
  return true;
}
