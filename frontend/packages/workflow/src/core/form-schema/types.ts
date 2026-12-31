/** 表单 Schema 共享类型：PC 设计器与移动端运行时共用同一包装契约。 */

import type { WorkflowFieldDescriptor } from '../form-field-descriptor.js';

/**
 * 规则节点：后端存储的动态 JSON，已知键给出宽松类型，其余键保留 unknown。
 * 运行期读写前需用 `isRuleNode` 与 `typeof`/`Array.isArray` 收窄。
 */
export interface RuleNode {
  [key: string]: unknown;
  $required?: unknown;
  calculate?: { expr?: unknown; strict?: unknown };
  children?: RuleNode[];
  control?: unknown;
  display?: boolean;
  effect?: { required?: unknown };
  field?: string;
  hidden?: boolean;
  options?: unknown;
  props?: Record<string, unknown>;
  title?: string;
  type?: string;
  validate?: unknown;
}

export interface FormRuleSchema {
  schemaVersion: number;
  engine: string;
  engineVersion: string;
  rule: RuleNode[];
  option: Record<string, unknown>;
}

/** 字段提取统一返回工作流描述符，不再降级为字段名字符串。 */
export type FormFieldMeta = WorkflowFieldDescriptor;

export type FieldPermission = 'editable' | 'hidden' | 'readonly' | 'required';

export type FieldPermissionMap = Record<string, FieldPermission | string>;

/**
 * 解析选项：
 * - `empty`（默认）：空内容返回空包装，供 PC 设计器新建表单；
 * - `throw`：空内容直接抛错，供 APP 运行期提示“尚未配置可填写表单”。
 */
export interface ParseFormRuleOptions {
  empty?: 'empty' | 'throw';
  emptyMessage?: string;
}
