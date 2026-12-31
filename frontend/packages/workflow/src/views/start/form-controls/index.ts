import type { Component } from 'vue';

import BillCodeField from './bill-code-field.vue';
import DictSelect from './dict-select.vue';
import HandlerSelect from './handler-select.vue';
import RemoteSelect from './remote-select.vue';
import UploadField from './upload-field.vue';

export { BillCodeField, DictSelect, HandlerSelect, RemoteSelect, UploadField };

/**
 * 注册在线表单的自定义运行期控件。
 * 类型名与 docs/contracts/workflow-form-controls.json、后端白名单保持一致；
 * 设计器画布由 designer-controls.ts 另行注册预览组件。
 */
// 组件名由表单规则类型契约固定（kebab 类型名），不能改为 PascalCase
/* eslint-disable vue/component-definition-name-casing, vue/multi-word-component-names */
export function registerFormControls(formCreate: {
  component: (name: string, component: Component) => void;
}) {
  formCreate.component('userSelect', HandlerSelect);
  formCreate.component('deptSelect', HandlerSelect);
  formCreate.component('dictSelect', DictSelect);
  formCreate.component('remoteSelect', RemoteSelect);
  formCreate.component('upload', UploadField);
  formCreate.component('billCode', BillCodeField);
}
/* eslint-enable vue/component-definition-name-casing, vue/multi-word-component-names */
