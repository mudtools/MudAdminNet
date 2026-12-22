/** 表单 Schema 共享核心：包装、归一化、字段提取、权限与校验。 */

export * from './envelope.js';
export { extractFormFields } from './fields.js';
export * from './linkage.js';
export * from './manifest.js';
export { normalizeFormRule, toDesignerRule } from './normalize.js';
export {
  applyFieldPermissions,
  // 与 core/model/field-permission 的节点权限行解析区分，避免同名覆盖
  parseFieldPermissions as parseFormFieldPermissionMap,
  stripHiddenFields,
} from './permissions.js';
export * from './submit.js';
export * from './tree.js';
export * from './types.js';
export { evaluateValidation, validateFormRule } from './validate.js';
