import type { FlowDocument } from '@mud/workflow/core';

import type { Ref } from 'vue';

import { markRaw, ref } from 'vue';

import { useVbenModal } from '@/components';
import { useMediaQuery } from '@vueuse/core';

import HandlerSelectModal from '../../handler/handler-select-modal.vue';

export interface PanelInstance {
  validate?: () => Promise<boolean>;
}

/** 表单设计页签实例：validate 只读校验，flush 把编辑态写入文档（保存前必须调用） */
export interface FormDesignTabInstance {
  flush?: () => string[];
  validate: () => string[];
}

/**
 * 设计器外壳状态：页签/浮层开关、预览与版本对比快照、面板引用。
 * 这些状态被多个 composable 共享，集中声明避免隐式读取 SFC 局部状态。
 */
export function useFlowChrome() {
  const activeTab = ref<'basic' | 'flow' | 'form' | 'release'>('flow');
  const outlineCollapsed = ref(false);
  const panelOpen = ref(false);
  const problemOpen = ref(false);
  /** 失效字段引用修复向导（WP5） */
  const staleRefOpen = ref(false);
  /** 缺描述符保存软拦截引导卡（三动作） */
  const descriptorGuideOpen = ref(false);
  const previewOpen = ref(false);
  const previewDocument = ref<FlowDocument | null>(null);
  const previewStepId = ref<null | string>(null);
  const previewStatusText = ref('');
  const versionCompareOpen = ref(false);
  const diffBase = ref<FlowDocument | null>(null);
  const diffTarget = ref<FlowDocument | null>(null);
  const diffLabel = ref('');
  const desktopPanel: Ref<null | PanelInstance> = ref(null);
  const mobilePanel: Ref<null | PanelInstance> = ref(null);
  const formDesignTab = ref<FormDesignTabInstance | null>(null);
  const releasePanel = ref<null | { autoValidate: () => void }>(null);
  const formSchemaBaseline = ref('');
  const isDesktop = useMediaQuery('(min-width: 1280px)');
  const isMobile = useMediaQuery('(max-width: 767px)');

  const [HandlerPicker, handlerPickerApi] = useVbenModal({
    connectedComponent: HandlerSelectModal,
  });

  return {
    activeTab,
    bindDesktopPanel: (el: unknown) => {
      desktopPanel.value = el as null | PanelInstance;
    },
    bindFormDesignTab: (el: unknown) => {
      formDesignTab.value = el as FormDesignTabInstance | null;
    },
    bindMobilePanel: (el: unknown) => {
      mobilePanel.value = el as null | PanelInstance;
    },
    bindReleasePanel: (el: unknown) => {
      releasePanel.value = el as null | { autoValidate: () => void };
    },
    descriptorGuideOpen,
    desktopPanel,
    diffBase,
    diffLabel,
    diffTarget,
    formDesignTab,
    formSchemaBaseline,
    HandlerPicker: markRaw(HandlerPicker),
    handlerPickerApi,
    isDesktop,
    isMobile,
    mobilePanel,
    outlineCollapsed,
    panelOpen,
    previewDocument,
    previewOpen,
    previewStepId,
    previewStatusText,
    problemOpen,
    releasePanel,
    staleRefOpen,
    versionCompareOpen,
  };
}
