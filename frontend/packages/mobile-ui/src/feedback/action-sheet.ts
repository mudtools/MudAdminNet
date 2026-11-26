import type { DialogAction, DialogOptions } from 'vant/es/dialog/types';

import type { MobileActionSheetAction, MobileActionSheetProps } from '../types';

import { createApp, h, ref } from 'vue';

import {
  closeDialog as closeVanDialog,
  showConfirmDialog as showVanConfirmDialog,
  showDialog as showVanDialog,
} from 'vant/es/dialog';

import MobileActionSheet from '../components/mobile-action-sheet.vue';

interface ActionSheetState {
  visible: boolean;
  props: MobileActionSheetProps;
  resolve?: (action: MobileActionSheetAction | undefined) => void;
}

const state = ref<ActionSheetState>({
  visible: false,
  props: { modelValue: false, actions: [] },
});

let host: ReturnType<typeof createApp> | undefined;

function render() {
  return h(MobileActionSheet, {
    ...state.value.props,
    modelValue: state.value.visible,
    'onUpdate:modelValue': (visible: boolean) => {
      state.value.visible = visible;
    },
    onSelect: (action: MobileActionSheetAction, index: number) => {
      state.value.props.onSelect?.(action, index);
      state.value.resolve?.(action);
      state.value.resolve = undefined;
    },
    onCancel: () => {
      state.value.props.onCancel?.();
      state.value.resolve?.(undefined);
      state.value.resolve = undefined;
    },
  });
}

const ActionSheetHost = {
  name: 'MobileActionSheetHost',
  setup: () => render,
};

function ensureHost() {
  if (host) return host;
  const root = document.createElement('div');
  document.body.append(root);
  host = createApp(ActionSheetHost);
  host.mount(root);
  return host;
}

export interface MobileActionSheetOptions extends Omit<
  MobileActionSheetProps,
  'modelValue' | 'onSelect' | 'onUpdate:modelValue'
> {
  actions: MobileActionSheetAction[];
  onSelect?: (action: MobileActionSheetAction, index: number) => void;
}

/** 打开动作面板；选择或取消后 resolve，Promise 不会泄漏。 */
export function mobileActionSheet(
  options: MobileActionSheetOptions,
): Promise<MobileActionSheetAction | undefined> {
  ensureHost();
  state.value = {
    visible: true,
    props: { ...options, modelValue: true },
  };
  return new Promise((resolve) => {
    state.value.resolve = resolve;
  });
}

/** 关闭当前动作面板并按取消处理。 */
export function closeMobileActionSheet() {
  state.value.visible = false;
  state.value.resolve?.(undefined);
  state.value.resolve = undefined;
}

/** 仅供测试或应用卸载时清理宿主。 */
export function disposeMobileActionSheets() {
  closeMobileActionSheet();
  host?.unmount();
  host = undefined;
}

/** 兼容直接使用 Vant Dialog 文本函数，但确认框统一由 mobileConfirm 返回三态。 */
export function showMobileAlert(options: DialogOptions) {
  return showVanDialog(options);
}

export function showMobileConfirm(
  options: DialogOptions,
): Promise<DialogAction | undefined> {
  return showVanConfirmDialog(options);
}

export function closeMobileAlert() {
  closeVanDialog();
}
