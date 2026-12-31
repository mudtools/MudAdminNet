<script lang="ts" setup>
import type { ExtendedModalApi, ModalProps } from './modal';

import {
  computed,
  nextTick,
  onBeforeUnmount,
  onDeactivated,
  provide,
  ref,
  useId,
  watch,
} from 'vue';

import { ExpandOutlined, FullscreenExitOutlined } from '@antdv-next/icons';
import { usePriorityValues } from '@mud/core/composables';
import { cn, ELEMENT_ID_MAIN_CONTENT } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Modal, Spin, Tooltip } from 'antdv-next';
import { merge } from 'lodash-es';

interface Props extends ModalProps {
  modalApi?: ExtendedModalApi;
}

const props = withDefaults(defineProps<Props>(), {
  appendToMain: false,
  destroyOnClose: false,
  modalApi: undefined,
});

const { t: $t } = useI18n();
const id = useId();
provide('DISMISSABLE_MODAL_ID', id);

const state = props.modalApi?.useStore?.();

const {
  appendToMain,
  cancelText,
  centered,
  class: modalClass,
  classes: modalClasses,
  closable,
  closeOnClickModal,
  closeOnPressEscape,
  confirmDisabled,
  confirmLoading,
  confirmText,
  contentClass,
  description,
  destroyOnClose,
  draggable,
  footer: showFooter,
  footerClass,
  fullscreen,
  fullscreenButton,
  header,
  headerClass,
  loading: showLoading,
  modal,
  overflow,
  showCancelButton,
  showConfirmButton,
  style: modalStyle,
  styles: modalStyles,
  submitting,
  title,
  titleTooltip,
  width: propWidth,
  zIndex,
} = usePriorityValues(props, state);

const shouldFullscreen = computed(() => fullscreen.value);
const shouldCentered = computed(
  () => centered.value && !shouldFullscreen.value,
);

const wrapClass = `vben-modal-${id}`;
const modalStylesComputed = computed(() => {
  const selfStyles: ModalProps['styles'] = {
    container: {
      '--ant-modal-content-padding': '0',
    },
    header: {
      padding:
        '12px var(--vben-popup-padding-right) 12px var(--vben-popup-padding-left)',
      borderBottom: '1px solid var(--ant-color-border)',
      '--ant-modal-header-margin-bottom': '0',
    },
    footer: {
      padding:
        '8px var(--vben-popup-padding-right) 8px var(--vben-popup-padding-left)',
      borderTop: '1px solid var(--ant-color-border)',
      '--ant-modal-footer-margin-top': '0',
    },
    close: {
      '--ant-padding': '12px',
    },
  };
  return merge({}, selfStyles, modalStyles.value ?? {});
});

const getContainer = computed(() => {
  if (!appendToMain.value) {
    return undefined;
  }
  return () =>
    (document.querySelector(
      `#${ELEMENT_ID_MAIN_CONTENT}>div:not(.absolute)>div`,
    ) as HTMLElement) ?? document.body;
});

const modalWidth = computed(() => {
  if (shouldFullscreen.value) return '100vw';
  if (propWidth.value != null) return propWidth.value;
  return 520;
});

const modalFooter = computed(() => (showFooter.value ? undefined : null));

/**
 * 全屏时内容区高度由弹窗本体分配（视口高度减去标题栏/底部栏），
 * Spin 的两层包裹必须一起撑满，否则内部内容拿不到可用高度。
 */
const spinClasses = computed(() =>
  fullscreen.value
    ? { container: 'h-full min-h-0', root: 'h-full min-h-0' }
    : undefined,
);

/** 拖动时弹窗与视口的最小留白（px） */
const DRAG_MARGIN = 8;
/** 标题栏内的交互元素不触发拖动 */
const DRAG_EXCLUDE_SELECTOR =
  'button, a, input, select, textarea, [role="button"], [role="tab"]';

/** 弹窗位移：只改 .ant-modal 的 transform，不参与布局流 */
const dragOffset = ref({ x: 0, y: 0 });
let dragElement: HTMLElement | null = null;
let dragLimits: null | { x: [number, number]; y: [number, number] } = null;
let dragStartPointer = { x: 0, y: 0 };
let dragStartOffset = { x: 0, y: 0 };

/** 收敛到合法区间；区间倒置（弹窗比视口大）时取上界，优先保证标题栏可见 */
function clampOffset(value: number, [min, max]: [number, number]) {
  if (max < min) {
    return min;
  }
  return Math.min(Math.max(value, min), max);
}

function handleDragMove(event: PointerEvent) {
  if (!dragElement || !dragLimits) {
    return;
  }
  const x = clampOffset(
    dragStartOffset.x + event.clientX - dragStartPointer.x,
    dragLimits.x,
  );
  const y = clampOffset(
    dragStartOffset.y + event.clientY - dragStartPointer.y,
    dragLimits.y,
  );
  dragOffset.value = { x, y };
  dragElement.style.transform = `translate3d(${x}px, ${y}px, 0)`;
}

function handleDragEnd() {
  window.removeEventListener('pointermove', handleDragMove);
  window.removeEventListener('pointerup', handleDragEnd);
  window.removeEventListener('pointercancel', handleDragEnd);
}

function resetDrag() {
  handleDragEnd();
  if (dragElement) {
    dragElement.style.transform = '';
    dragElement = null;
  }
  dragLimits = null;
  dragOffset.value = { x: 0, y: 0 };
}

function handleDragStart(event: PointerEvent) {
  if (!draggable.value || shouldFullscreen.value || event.button !== 0) {
    return;
  }
  if ((event.target as HTMLElement | null)?.closest(DRAG_EXCLUDE_SELECTOR)) {
    return;
  }
  const element = (
    event.currentTarget as HTMLElement | null
  )?.closest<HTMLElement>('.ant-modal');
  if (!element) {
    return;
  }
  event.preventDefault();
  dragElement = element;
  dragStartPointer = { x: event.clientX, y: event.clientY };
  dragStartOffset = { ...dragOffset.value };
  // 起点矩形扣除已有位移，还原弹窗的基准位置，使边界判断与拖动次数无关
  const rect = element.getBoundingClientRect();
  const base = {
    bottom: rect.bottom - dragStartOffset.y,
    left: rect.left - dragStartOffset.x,
    right: rect.right - dragStartOffset.x,
    top: rect.top - dragStartOffset.y,
  };
  dragLimits = overflow.value
    ? {
        x: [Number.NEGATIVE_INFINITY, Number.POSITIVE_INFINITY],
        y: [Number.NEGATIVE_INFINITY, Number.POSITIVE_INFINITY],
      }
    : {
        x: [
          DRAG_MARGIN - base.left,
          window.innerWidth - DRAG_MARGIN - base.right,
        ],
        y: [
          DRAG_MARGIN - base.top,
          window.innerHeight - DRAG_MARGIN - base.bottom,
        ],
      };
  window.addEventListener('pointermove', handleDragMove);
  window.addEventListener('pointerup', handleDragEnd);
  window.addEventListener('pointercancel', handleDragEnd);
}

// 打开/全屏切换/卸载时清空位移，避免下次打开沿用上一次的 transform
let resizeRaf: null | number = null;
let openedRaf: null | number = null;
let unmounted = false;

function cancelPendingFrames() {
  if (resizeRaf !== null) {
    cancelAnimationFrame(resizeRaf);
    resizeRaf = null;
  }
  if (openedRaf !== null) {
    cancelAnimationFrame(openedRaf);
    openedRaf = null;
  }
}

watch(shouldFullscreen, () => {
  resetDrag();
  // 全屏切换会改变内容区尺寸，第三方预览器（如表格/PDF）只在 resize 时重新测量
  if (resizeRaf !== null) {
    cancelAnimationFrame(resizeRaf);
  }
  nextTick(() => {
    if (unmounted) {
      return;
    }
    resizeRaf = requestAnimationFrame(() => {
      resizeRaf = null;
      window.dispatchEvent(new Event('resize'));
    });
  });
});
onBeforeUnmount(() => {
  unmounted = true;
  cancelPendingFrames();
  resetDrag();
});

// 在开启 keepAlive 情况下,直接通过浏览器按钮/手势等返回不会关闭弹窗
onDeactivated(() => {
  if (!appendToMain.value) {
    props.modalApi?.close();
  }
});

// onOpened 回调
watch(
  () => state?.value?.isOpen,
  (v) => {
    if (v) {
      resetDrag();
      if (openedRaf !== null) {
        cancelAnimationFrame(openedRaf);
      }
      nextTick(() => {
        if (unmounted) {
          return;
        }
        openedRaf = requestAnimationFrame(() => {
          openedRaf = null;
          props.modalApi?.onOpened();
        });
      });
    }
  },
);

function handleFullscreen() {
  props.modalApi?.setState((prev) => ({
    ...prev,
    fullscreen: !fullscreen.value,
  }));
}

function handleCancel() {
  if (submitting.value) {
    return;
  }
  props.modalApi?.close();
}

function handleClosed() {
  resetDrag();
  props.modalApi?.onClosed();
}
</script>

<template>
  <Modal
    :open="state?.isOpen"
    :centered="shouldCentered"
    :closable="closable"
    :mask="modal"
    :mask-closable="closeOnClickModal && !submitting"
    :keyboard="closeOnPressEscape && !submitting"
    :z-index="zIndex"
    :width="modalWidth"
    :get-container="getContainer"
    :destroy-on-hidden="destroyOnClose"
    :wrap-class-name="
      cn('vben-modal', wrapClass, { 'vben-modal-fullscreen': shouldFullscreen })
    "
    :class="modalClass"
    :classes="modalClasses"
    :style="modalStyle"
    :styles="modalStylesComputed"
    :footer="modalFooter"
    @cancel="handleCancel"
    :after-close="handleClosed"
  >
    <template v-if="header" #title>
      <div
        :class="
          cn('flex items-center pr-6', headerClass, {
            'cursor-move select-none': draggable && !shouldFullscreen,
          })
        "
        @pointerdown="handleDragStart"
      >
        <div class="flex min-w-0 flex-1 items-center gap-2">
          <slot name="title">
            {{ title }}
            <Tooltip v-if="titleTooltip">
              <template #title>{{ titleTooltip }}</template>
              <span
                class="text-muted-foreground ml-1 inline-flex size-3.5 cursor-help items-center justify-center rounded-full border text-[10px] leading-none"
              >
                ?
              </span>
            </Tooltip>
          </slot>
        </div>
        <span
          v-if="description"
          class="text-muted-foreground ml-3 shrink-0 text-xs"
        >
          <slot name="description">{{ description }}</slot>
        </span>
        <!-- 标题栏右侧操作区，位于全屏/关闭按钮之前 -->
        <slot name="header-extra"></slot>
        <Button
          v-if="fullscreenButton"
          type="text"
          size="small"
          class="flex-center ml-3 size-6 rounded-full"
          @click="handleFullscreen"
          @pointerdown.stop
        >
          <FullscreenExitOutlined v-if="fullscreen" class="size-3.5" />
          <ExpandOutlined v-else class="size-3.5" />
        </Button>
      </div>
    </template>

    <Spin
      :classes="spinClasses"
      :spinning="!!(showLoading || submitting)"
      size="large"
    >
      <div
        :class="
          fullscreen
            ? cn('relative h-full min-h-40 overflow-y-auto', contentClass, {
                'pointer-events-none': showLoading || submitting,
              })
            : showFooter
              ? cn(
                  'relative max-h-[70vh] min-h-40 overflow-y-auto',
                  contentClass,
                  {
                    'pointer-events-none': showLoading || submitting,
                  },
                )
              : cn(
                  'relative max-h-[80vh] min-h-40 overflow-y-auto',
                  contentClass,
                  {
                    'pointer-events-none': showLoading || submitting,
                  },
                )
        "
      >
        <!-- 内边距放在滚动区域内部，滚动条出现时不会吃掉右侧留白 -->
        <div
          :class="cn('vben-modal-content', { 'h-full min-h-0': fullscreen })"
        >
          <slot></slot>
        </div>
      </div>
    </Spin>

    <template v-if="showFooter" #footer>
      <div
        :class="cn('flex flex-row items-center justify-end gap-2', footerClass)"
      >
        <slot name="prepend-footer"></slot>
        <slot name="footer">
          <Button
            v-if="showCancelButton"
            :disabled="submitting"
            @click="() => modalApi?.onCancel()"
          >
            <slot name="cancelText">{{
              cancelText || $t('common.cancel')
            }}</slot>
          </Button>
          <slot name="center-footer"></slot>
          <Button
            v-if="showConfirmButton"
            type="primary"
            :disabled="confirmDisabled"
            :loading="confirmLoading || submitting"
            @click="() => modalApi?.onConfirm()"
          >
            <slot name="confirmText">{{
              confirmText || $t('common.confirm')
            }}</slot>
          </Button>
        </slot>
        <slot name="append-footer"></slot>
      </div>
    </template>
  </Modal>
</template>

<style>
.vben-modal {
  /* 弹窗统一内边距基线：左 24px、右 32px（左侧标签列右对齐，右侧需光学补偿）、上下 24px */
  --vben-popup-padding-left: 24px;
  --vben-popup-padding-right: 32px;
  --vben-popup-padding-y: 24px;
}

.vben-modal .ant-modal-body {
  padding: 0;
}

.vben-modal-content {
  padding: var(--vben-popup-padding-y) var(--vben-popup-padding-right)
    var(--vben-popup-padding-y) var(--vben-popup-padding-left);
}

/* 表单末项不再叠加 antd 的 24px 下间距，底部留白只由内容区内边距决定；
   只匹配表单直接子级，避免栅格内最后一项被误伤。 */
.vben-modal .ant-form > .ant-form-item:last-child {
  --ant-form-item-margin-bottom: 0px;
}

/** 临时解决modal-fullscreen全屏body超出滚动 **/
.vben-modal-fullscreen {
  overflow: hidden !important;
}

.vben-modal-fullscreen .ant-modal {
  --ant-border-radius-lg: 0;

  top: 0;
  max-width: 100vw;
  padding-bottom: 0;
  margin: 0;
}

.vben-modal-fullscreen .ant-modal-container {
  display: flex;
  flex-direction: column;
  height: 100vh;
  border-radius: 0;
}

.vben-modal-fullscreen .ant-modal-body {
  flex: 1;

  /* 允许内容区收缩到视口剩余高度，由内部容器自行滚动 */
  min-height: 0;
  overflow: auto;
}
</style>
