/**
 * 移动端在线表单引擎稳定出口。
 *
 * 包装解析复用 `@mud/workflow/core` 的 parseFormRule，仅把空内容策略固定为
 * 运行期抛错；字段权限解析与 hidden 剥离同样复用核心实现。
 */

import type { StartFormSchema } from './types.js';

import { $t as t } from '@/locales';
import { parseFormRule } from '@mud/workflow/core';

/** 运行期解析：空内容视为「未配置可填写表单」，直接抛中文错误。 */
export function parseStartFormRule(content?: null | string): StartFormSchema {
  return parseFormRule(content, {
    empty: 'throw',
    emptyMessage: t('pages.app.start.emptyForm'),
  });
}

export * from './control-resolver.js';
export * from './form-data.js';
export * from './linkage.js';
export * from './node-builder.js';
export * from './types.js';
export * from './validation.js';

// 与节点权限行解析（core/model/field-permission）区分，沿用端内既有命名。
export {
  parseFormFieldPermissionMap as parseFieldPermissions,
  stripHiddenFields,
  stripSubmitFormData,
} from '@mud/workflow/core';
