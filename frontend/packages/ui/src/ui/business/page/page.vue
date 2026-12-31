<script setup lang="ts">
import type { StyleValue } from 'vue';

import type { PageProps } from './types';

import {
  computed,
  nextTick,
  onActivated,
  onBeforeUnmount,
  onMounted,
  ref,
  useTemplateRef,
  watch,
} from 'vue';

import { cn, CSS_VARIABLE_LAYOUT_CONTENT_HEIGHT } from '@mud/foundation';

defineOptions({
  name: 'Page',
});

const { autoContentHeight = false, heightOffset = 0 } =
  defineProps<PageProps>();

const headerHeight = ref(0);
const footerHeight = ref(0);
const shouldAutoHeight = ref(false);
/** 测量得到的 content 可见高度（px）；为空时回退到布局内容区高度变量 */
const measuredHeight = ref<null | number>(null);

const rootRef = useTemplateRef<HTMLDivElement>('rootRef');
const headerRef = useTemplateRef<HTMLDivElement>('headerRef');
const footerRef = useTemplateRef<HTMLDivElement>('footerRef');

const contentStyle = computed<StyleValue>(() => {
  if (!autoContentHeight) {
    return {};
  }
  const height =
    measuredHeight.value === null
      ? `calc(var(${CSS_VARIABLE_LAYOUT_CONTENT_HEIGHT}) - ${headerHeight.value}px - ${footerHeight.value}px - ${heightOffset}px)`
      : `calc(${measuredHeight.value}px - ${heightOffset}px)`;
  return {
    height,
    overflowY: shouldAutoHeight.value ? 'auto' : 'unset',
  };
});

/**
 * content 可见高度 = 视口高度 - 页面顶部偏移 - 页头/页脚高度。
 * 不能反推内容区自身高度：内容较短（如空表格）时会形成“越算越小”的反馈，
 * 导致表格无法铺满可视区域。
 */
function measureContentHeight() {
  const root = rootRef.value;
  if (!root) {
    measuredHeight.value = null;
    return;
  }
  // 处于 KeepAlive 隐藏状态时保持上次结果，避免按 0 偏移算出错误高度
  if (root.getClientRects().length === 0) {
    return;
  }
  headerHeight.value = headerRef.value?.offsetHeight || 0;
  footerHeight.value = footerRef.value?.offsetHeight || 0;

  const viewHeight =
    document.documentElement.clientHeight || window.innerHeight;
  const top = Math.max(root.getBoundingClientRect().top, 0);
  const available = Math.round(
    viewHeight - top - headerHeight.value - footerHeight.value,
  );
  measuredHeight.value = available > 0 ? available : null;
}

let autoHeightTimer: ReturnType<typeof setTimeout> | undefined;
let remeasureTimer: ReturnType<typeof setTimeout> | undefined;

function clearHeightTimers() {
  if (autoHeightTimer) {
    clearTimeout(autoHeightTimer);
    autoHeightTimer = undefined;
  }
  if (remeasureTimer) {
    clearTimeout(remeasureTimer);
    remeasureTimer = undefined;
  }
}

async function calcContentHeight() {
  if (!autoContentHeight) {
    return;
  }
  clearHeightTimers();
  shouldAutoHeight.value = false;
  await nextTick();
  measureContentHeight();

  autoHeightTimer = setTimeout(() => {
    autoHeightTimer = undefined;
    shouldAutoHeight.value = true;
  }, 30);
  // 路由过渡的位移会短暂影响顶部偏移，过渡结束后再校准一次
  remeasureTimer = setTimeout(() => {
    remeasureTimer = undefined;
    measureContentHeight();
  }, 320);
}

let resizeFrame = 0;
function handleWindowResize() {
  cancelAnimationFrame(resizeFrame);
  resizeFrame = requestAnimationFrame(measureContentHeight);
}

let resizeObserver: ResizeObserver | undefined;

onMounted(() => {
  void calcContentHeight();
  window.addEventListener('resize', handleWindowResize);
  if (!autoContentHeight || typeof ResizeObserver === 'undefined') {
    return;
  }
  // 页头/页脚可能晚于页面挂载才渲染（如操作栏随数据加载出现），
  // 需在节点变化时重新绑定监听并测量，否则内容区不会让出页脚高度
  resizeObserver = new ResizeObserver(handleWindowResize);
  watch(
    [headerRef, footerRef],
    ([header, footer]) => {
      resizeObserver?.disconnect();
      if (header) resizeObserver?.observe(header);
      if (footer) resizeObserver?.observe(footer);
      handleWindowResize();
    },
    { flush: 'post', immediate: true },
  );
});

onActivated(() => {
  if (autoContentHeight) {
    void nextTick(measureContentHeight);
  }
});

onBeforeUnmount(() => {
  clearHeightTimers();
  window.removeEventListener('resize', handleWindowResize);
  cancelAnimationFrame(resizeFrame);
  resizeObserver?.disconnect();
});
</script>

<template>
  <div ref="rootRef" class="relative flex min-h-full min-w-0 flex-col">
    <div
      v-if="
        description ||
        $slots.description ||
        title ||
        $slots.title ||
        $slots.extra
      "
      ref="headerRef"
      :class="
        cn(
          'border-border bg-card relative flex items-end border-b px-6 py-4',
          headerClass,
        )
      "
    >
      <div class="flex-auto">
        <slot name="title">
          <div
            v-if="title"
            class="text-foreground mb-2 flex items-center gap-2 text-lg font-semibold"
          >
            <span
              v-if="icon"
              aria-hidden="true"
              class="text-primary size-5 shrink-0"
              :class="icon"
            ></span>
            <span>{{ title }}</span>
          </div>
        </slot>

        <slot name="description">
          <p v-if="description" class="text-muted-foreground">
            {{ description }}
          </p>
        </slot>
      </div>

      <div v-if="$slots.extra" :class="extraClass">
        <slot name="extra"></slot>
      </div>
    </div>

    <div :class="cn('h-full min-w-0 p-3', contentClass)" :style="contentStyle">
      <slot></slot>
    </div>
    <div
      v-if="$slots.footer"
      ref="footerRef"
      :class="cn('align-center bg-card flex px-6 py-4', footerClass)"
    >
      <slot name="footer"></slot>
    </div>
  </div>
</template>
