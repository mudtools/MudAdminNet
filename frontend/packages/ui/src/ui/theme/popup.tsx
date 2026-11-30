import type { MessageInstance } from 'antdv-next/dist/message/interface';
import type { ModalStaticFunctions } from 'antdv-next/dist/modal/confirm';
import type { NotificationInstance } from 'antdv-next/dist/notification/interface';

import { defineComponent } from 'vue';

import { App, message, Modal, notification } from 'antdv-next';

type WindowWithPopup = Window & {
  message?: MessageInstance;
  modal?: Omit<ModalStaticFunctions, 'warn'>;
  notification?: NotificationInstance;
};

function popupWindow() {
  return window as WindowWithPopup;
}

/**
 * 初始化全局弹窗方法（静态 API 作为 fallback）。
 *
 * 在 `app.mount` 之前调用，防止路由守卫等早期逻辑访问 `window.message` 时报错；
 * `app.mount` 之后由 `<PopupContext />` 用带上下文的实例覆盖。
 */
export function initGlobalPopupContext() {
  const target = popupWindow();
  if (!target.message) {
    target.message = message;
  }
  if (!target.modal) {
    target.modal = Modal;
  }
  if (!target.notification) {
    target.notification = notification;
  }
}

/**
 * 弹窗上下文：把 antd App 上下文中的实例挂到 window，供静态调用处复用主题。
 * @see https://ant.design/components/app-cn#global-scene-redux
 */
export const PopupContext = defineComponent({
  name: 'PopupContext',
  setup() {
    const staticFunction = App.useApp();
    const target = popupWindow();
    target.message = staticFunction.message;
    target.modal = staticFunction.modal;
    target.notification = staticFunction.notification;

    return () => null;
  },
});
