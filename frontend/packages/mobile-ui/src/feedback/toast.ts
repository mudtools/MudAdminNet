import type { ToastWrapperInstance } from 'vant/es/toast';

import type { Component } from 'vue';

import type {
  MobileToastHandle,
  MobileToastOptions,
  MobileToastType,
  MobileToastVariant,
} from '../types';

import { createApp, h, ref } from 'vue';

import {
  closeToast as closeVanToast,
  setToastDefaultOptions as setVanToastDefaultOptions,
  showToast as showVanToast,
} from 'vant/es/toast';

import MobileToast from '../components/mobile-toast.vue';

interface ToastState {
  visible: boolean;
  options: MobileToastOptions;
  onClosed?: () => void;
}

let toastDefaults: Partial<MobileToastOptions> = {};
let loadingDefaults: MobileToastOptions = {
  message: '加载中...',
  duration: 0,
  forbidClick: true,
};
let activeToast:
  | undefined
  | {
      close: () => void;
      id: number;
    };
let sequence = 0;

const state = ref<ToastState>({
  visible: false,
  options: { message: '' },
});

function render() {
  return h(MobileToast, {
    ...state.value.options,
    modelValue: state.value.visible,
    'onUpdate:modelValue': (visible: boolean) => {
      state.value.visible = visible;
    },
    onClose: () => {
      if (state.value.visible) return;
      const callback = state.value.onClosed;
      state.value.onClosed = undefined;
      callback?.();
    },
  });
}

const ToastHost: Component = {
  name: 'MobileToastHost',
  setup: () => render,
};

let host: ReturnType<typeof createApp> | undefined;

function ensureHost() {
  if (host) return host;
  const root = document.createElement('div');
  document.body.append(root);
  host = createApp(ToastHost);
  host.mount(root);
  return host;
}

function closeActive() {
  if (!activeToast) return;
  const current = activeToast;
  activeToast = undefined;
  state.value.visible = false;
  current.close();
}

function show(options: MobileToastOptions): MobileToastHandle {
  closeActive();
  ensureHost();
  const id = ++sequence;
  state.value = {
    visible: true,
    options,
    onClosed: options.onClose,
  };
  const handle: MobileToastHandle = {
    close: () => {
      if (activeToast?.id !== id) return;
      closeActive();
    },
  };
  activeToast = { id, close: handle.close };
  return handle;
}

function createMethod(type: MobileToastVariant) {
  return (
    message: MobileToastOptions | MobileToastOptions['message'] = '',
  ): MobileToastHandle => {
    const options: MobileToastOptions =
      typeof message === 'object' ? message : { message };
    return show({ ...toastDefaults, ...options, type });
  };
}

/** 文本提示。 */
export const mobileToast = createMethod('text');
/** 加载提示，duration 固定为 0，必须由调用方关闭。 */
export const mobileLoading = (
  message: MobileToastOptions | MobileToastOptions['message'] = '加载中...',
): MobileToastHandle => {
  return show({
    ...loadingDefaults,
    ...(typeof message === 'object' ? message : { message }),
    duration: 0,
    forbidClick: true,
    type: 'loading',
  });
};
/** 成功提示。 */
export const mobileSuccess = createMethod('success');
/** 失败提示。 */
export const mobileFail = createMethod('fail');

/** 关闭当前提示。 */
export function closeMobileToast() {
  closeActive();
  closeVanToast();
}

/** 兼容直接使用 Vant 文本函数调用的场景。 */
export const showMobileToast = mobileToast;
/** 文本函数签名与 Vant 兼容的显式入口。 */
export const showMobileTextToast = mobileToast;

/** 统一设置本包命令式 Toast 默认值。 */
export function setMobileToastDefaultOptions(
  type: MobileToastOptions | MobileToastType,
  options?: MobileToastOptions,
) {
  if (typeof type === 'string') {
    const defaults = options ?? {};
    toastDefaults = { ...toastDefaults, ...defaults, type };
    setVanToastDefaultOptions(type, defaults);
    return;
  }
  toastDefaults = { ...type };
  setVanToastDefaultOptions(type);
}

/** 设置加载提示默认值。 */
export function setMobileLoadingDefaultOptions(options: MobileToastOptions) {
  loadingDefaults = {
    ...loadingDefaults,
    ...options,
    duration: 0,
    forbidClick: true,
    type: 'loading',
  };
  setVanToastDefaultOptions('loading', loadingDefaults);
}

/** 关闭 Vant 底层实例；仅用于迁移期或第三方调用兼容。 */
export function closeLegacyToast(all?: boolean) {
  closeVanToast(all);
}

/** 返回当前是否有本包命令式提示。 */
export function isMobileToastVisible() {
  return activeToast !== undefined;
}

/** Vant 实例类型保留为兼容别名。 */
export type MobileToastInstance = ToastWrapperInstance;

// showToast 的字符串重载在本包由 mobileToast/showMobileToast 提供。
void showVanToast;
