import type { Ref } from 'vue';

import { nextTick, onMounted, ref } from 'vue';

import { useResizeObserver } from '@vueuse/core';

/**
 * 工具栏响应式溢出收纳。
 *
 * 测量容器内所有带 `data-toolbar-key` 的元素自然宽度，超出可用宽度的元素
 * 将被记录到 `hiddenKeys` 中，由调用方隐藏并收纳进「更多」下拉菜单。
 * 容器无真实布局（如单元测试环境）时全部展示，避免误隐藏。
 */
export function useToolbarOverflow(containerRef: Ref<HTMLElement | undefined>) {
  const hiddenKeys = ref<string[]>([]);
  let running = false;
  let pending = false;

  async function measure() {
    if (running) {
      pending = true;
      return;
    }
    running = true;
    try {
      const container = containerRef.value;
      // 无布局环境（宽度为 0）不收纳，保证测试与首屏稳定
      if (!container || !container.clientWidth) {
        if (hiddenKeys.value.length) {
          hiddenKeys.value = [];
        }
        return;
      }

      // 需要先让所有元素可见，才能拿到真实自然宽度
      if (hiddenKeys.value.length) {
        hiddenKeys.value = [];
        await nextTick();
      }

      const items = Array.from(
        container.querySelectorAll<HTMLElement>('[data-toolbar-key]'),
      );
      if (!items.length) {
        return;
      }

      const gap = 8;
      const moreWidth = 96;
      const widths = items.map((item) => item.offsetWidth);
      const total =
        widths.reduce((sum, width) => sum + width, 0) +
        gap * (items.length - 1);
      if (total <= container.clientWidth) {
        return;
      }

      const limit = container.clientWidth - moreWidth - gap;
      let used = 0;
      const hidden: string[] = [];
      items.forEach((item, index) => {
        const width = (widths[index] ?? 0) + (used ? gap : 0);
        if (used + width <= limit) {
          used += width;
        } else {
          hidden.push(item.dataset.toolbarKey as string);
        }
      });
      hiddenKeys.value = hidden;
    } finally {
      running = false;
      if (pending) {
        pending = false;
        void measure();
      }
    }
  }

  useResizeObserver(containerRef, () => {
    void measure();
  });

  onMounted(() => {
    void nextTick(() => measure());
  });

  return { hiddenKeys, measure };
}
