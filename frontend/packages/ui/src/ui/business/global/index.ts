import type { App } from 'vue';

import { Button as AButton } from 'antdv-next';

import { ActionButton } from '../action-button';

/**
 * 全局组件注册（两端共用）。
 * - `AButton`：antdv-next Button 的全局别名，页面无需逐个 import；
 * - `ActionButton`：表格操作列专用按钮。
 */
export function setupGlobalComponent(app: App) {
  app.component('AButton', AButton);
  app.component('ActionButton', ActionButton);
}

export { ActionButton };
