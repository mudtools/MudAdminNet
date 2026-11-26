import type { Component } from 'vue';

import type {
  MobileConfirmDialogOptions,
  MobileDialogInterceptor,
} from '../types';

import { createApp, h, ref } from 'vue';

import MobileDialog from '../components/mobile-dialog.vue';

type DialogAction = 'cancel' | 'confirm' | 'dismiss';

interface DialogState {
  visible: boolean;
  options: MobileConfirmDialogOptions;
  resolve: (action: DialogAction) => void;
  settled: boolean;
}

const state = ref<DialogState>({
  visible: false,
  options: { message: '' },
  resolve: () => {},
  settled: true,
});

let activeDialog: DialogState | undefined;

function settle(current: DialogState, action: DialogAction) {
  if (current.settled) return;
  current.settled = true;
  current.resolve(action);
}

function closeWithAction(
  current: DialogState,
  action: Exclude<DialogAction, 'dismiss'>,
) {
  return async () => {
    if (current.settled) return;
    const hook = current.options.beforeClose;
    if (hook && !(await hook())) {
      current.visible = true;
      return;
    }
    await current.options[action === 'confirm' ? 'onConfirm' : 'onCancel']?.();
    settle(current, action);
    if (activeDialog === current) activeDialog = undefined;
    state.value.visible = false;
  };
}

function renderDialog() {
  const current = state.value;
  return h(MobileDialog, {
    ...current.options,
    modelValue: current.visible,
    beforeClose: undefined,
    'onUpdate:modelValue': (visible: boolean) => {
      current.visible = visible;
    },
    onConfirm: closeWithAction(current, 'confirm'),
    onCancel: closeWithAction(current, 'cancel'),
  });
}

const DialogHost: Component = {
  name: 'MobileDialogHost',
  setup: () => renderDialog,
};

let host: ReturnType<typeof createApp> | undefined;

function ensureHost() {
  if (host) return host;
  const root = document.createElement('div');
  document.body.append(root);
  host = createApp(DialogHost);
  host.mount(root);
  return host;
}

function dismiss() {
  if (!activeDialog) return;
  const current = activeDialog;
  activeDialog = undefined;
  state.value.visible = false;
  settle(current, 'dismiss');
}

/** 弹出确认框；遮罩或关闭视为 dismiss，不会误报同意。 */
export function mobileConfirm(
  options: MobileConfirmDialogOptions,
): Promise<DialogAction> {
  if (activeDialog) dismiss();
  ensureHost();
  return new Promise<DialogAction>((resolve) => {
    const current: DialogState = {
      visible: true,
      options,
      resolve,
      settled: false,
    };
    activeDialog = current;
    state.value = current;
  });
}

/** 关闭当前确认框并返回 dismiss。 */
export function closeMobileDialog() {
  dismiss();
}

/** 仅供测试或应用卸载时清理宿主。 */
export function disposeMobileDialogs() {
  host?.unmount();
  host = undefined;
  activeDialog = undefined;
  state.value = {
    visible: false,
    options: { message: '' },
    resolve: () => {},
    settled: true,
  };
}

// 统一关闭策略的公开拦截器类型，便于调用方实现异步确认。
export type MobileDialogBeforeClose = MobileDialogInterceptor;
