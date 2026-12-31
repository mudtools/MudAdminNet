import type { VisibleDomRect } from '@mud/foundation';

import type { CSSProperties } from 'vue';

import { computed, onMounted, onUnmounted, ref } from 'vue';

import {
  CSS_VARIABLE_LAYOUT_CONTENT_HEIGHT,
  CSS_VARIABLE_LAYOUT_CONTENT_WIDTH,
  CSS_VARIABLE_LAYOUT_HEADER_HEIGHT,
  getElementVisibleRect,
} from '@mud/foundation';
import { useCssVar } from '@vueuse/core';

/**
 * @zh_CN content style
 */
export function useLayoutContentStyle() {
  let resizeObserver: null | ResizeObserver = null;
  let calcTimer: null | ReturnType<typeof setTimeout> = null;
  const contentElement = ref<HTMLDivElement | null>(null);
  const visibleDomRect = ref<null | VisibleDomRect>(null);
  const contentHeight = useCssVar(CSS_VARIABLE_LAYOUT_CONTENT_HEIGHT);
  const contentWidth = useCssVar(CSS_VARIABLE_LAYOUT_CONTENT_WIDTH);

  const overlayStyle = computed((): CSSProperties => {
    const { height, left, top, width } = visibleDomRect.value ?? {};
    // 路由切换（out-in 过渡）期间内容区会短暂变空、高度塌缩为 0，
    // 此时遮罩至少铺满内容区顶部以下的剩余视口高度，保证加载动画居中而不是贴顶。
    const viewHeight = Math.max(
      document.documentElement.clientHeight,
      window.innerHeight,
    );
    const overlayHeight = Math.max(height ?? 0, viewHeight - (top ?? 0));
    return {
      height: `${Math.max(overlayHeight, 0)}px`,
      left: `${left}px`,
      pointerEvents: 'none',
      position: 'fixed',
      top: `${top}px`,
      width: `${width}px`,
      zIndex: 150,
    };
  });

  const recalc = () => {
    visibleDomRect.value = getElementVisibleRect(contentElement.value);
    contentHeight.value = `${visibleDomRect.value.height}px`;
    contentWidth.value = `${visibleDomRect.value.width}px`;
  };

  const scheduleCalc = () => {
    if (calcTimer !== null) {
      clearTimeout(calcTimer);
    }
    calcTimer = setTimeout(() => {
      calcTimer = null;
      recalc();
    }, 16);
  };

  const handleWindowResize = () => {
    scheduleCalc();
  };

  onMounted(() => {
    window.addEventListener('resize', handleWindowResize);
    if (contentElement.value && !resizeObserver) {
      resizeObserver = new ResizeObserver(() => scheduleCalc());
      resizeObserver.observe(contentElement.value);
    }
  });

  onUnmounted(() => {
    window.removeEventListener('resize', handleWindowResize);
    if (calcTimer !== null) {
      clearTimeout(calcTimer);
      calcTimer = null;
    }
    resizeObserver?.disconnect();
    resizeObserver = null;
  });

  return { contentElement, overlayStyle, visibleDomRect };
}

export function useLayoutHeaderStyle() {
  const headerHeight = useCssVar(CSS_VARIABLE_LAYOUT_HEADER_HEIGHT);

  return {
    getLayoutHeaderHeight: () => {
      return Number.parseInt(`${headerHeight.value}`, 10);
    },
    setLayoutHeaderHeight: (height: number) => {
      headerHeight.value = `${height}px`;
    },
  };
}
