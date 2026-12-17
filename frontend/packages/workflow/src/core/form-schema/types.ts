/** 表单 Schema 共享类型：PC 设计器与移动端运行时共用同一包装契约。 */

import type { WorkflowFieldDescriptor } from '../form-field-descriptor.js';

export interface FormRuleSchema {
  schemaVersion: number;
  engine: string;
  engineVersion: string;
  rule: any[];
  option: Record<string, any>;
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
