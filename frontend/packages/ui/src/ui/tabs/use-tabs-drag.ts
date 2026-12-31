import type { EmitType } from '@mud/core';

import type { TabsProps } from './types';

import { nextTick, onMounted, onUnmounted, ref, watch } from 'vue';

import { useIsMobile, useSortable } from '@mud/core/composables';

// 可能会找到拖拽的子元素，这里需要确保拖拽的dom时tab元素
function findParentElement(element: HTMLElement) {
  const parentCls = 'group';
  return element.classList.contains(parentCls)
    ? element
    : element.closest(`.${parentCls}`);
}

export function useTabsDrag(props: TabsProps, emit: EmitType) {
  const destroySortableRef = ref<(() => void) | null>(null);
  let generation = 0;

  function disposeSortable() {
    generation += 1;
    destroySortableRef.value?.();
    destroySortableRef.value = null;
  }

  async function initTabsSortable() {
    const token = ++generation;
    destroySortableRef.value?.();
    destroySortableRef.value = null;
    await nextTick();
    if (token !== generation) {
      return;
    }

    const el = document.querySelectorAll(
      `.${props.contentClass}`,
    )?.[0] as HTMLElement;

    if (!el) {
      console.warn('Element not found for sortable initialization');
      return;
    }

    const resetElState = async () => {
      el.style.cursor = 'default';
      // el.classList.remove('dragging');
      el.querySelector('.draggable')?.classList.remove('dragging');
    };

    const { destroySortable, initializeSortable } = useSortable(el, {
      filter: (_evt, target: HTMLElement) => {
        const parent = findParentElement(target);
        const draggable = parent?.classList.contains('draggable');
        return !draggable || !props.draggable;
      },
      onEnd(evt) {
        const { newIndex, oldIndex } = evt;
        const originalEvent =
          'originalEvent' in evt
            ? (evt as { originalEvent?: Event }).originalEvent
            : undefined;
        const srcElement = originalEvent?.srcElement;

        if (!(srcElement instanceof HTMLElement)) {
          resetElState();
          return;
        }

        const srcParent = findParentElement(srcElement);

        if (!srcParent) {
          resetElState();
          return;
        }

        if (!srcParent.classList.contains('draggable')) {
          resetElState();

          return;
        }

        if (
          oldIndex !== undefined &&
          newIndex !== undefined &&
          !Number.isNaN(oldIndex) &&
          !Number.isNaN(newIndex) &&
          oldIndex !== newIndex
        ) {
          emit('sortTabs', oldIndex, newIndex);
        }
        resetElState();
      },
      onMove(evt) {
        const parent = findParentElement(evt.related);
        if (parent?.classList.contains('draggable') && props.draggable) {
          const isCurrentAffix = evt.dragged.classList.contains('affix-tab');
          const isRelatedAffix = evt.related.classList.contains('affix-tab');
          // 不允许在固定的tab和非固定的tab之间互相拖拽
          return isCurrentAffix === isRelatedAffix;
        } else {
          return false;
        }
      },
      onStart: () => {
        el.style.cursor = 'grabbing';
        el.querySelector('.draggable')?.classList.add('dragging');
        // el.classList.add('dragging');
      },
    });

    destroySortableRef.value = destroySortable;
    await initializeSortable();
    if (token !== generation) {
      destroySortable();
      if (destroySortableRef.value === destroySortable) {
        destroySortableRef.value = null;
      }
    }
  }

  async function init() {
    const { isMobile } = useIsMobile();

    // 移动端下tab不需要拖拽
    if (isMobile.value) {
      return;
    }
    initTabsSortable();
  }

  onMounted(init);

  watch(
    () => props.styleType,
    () => {
      disposeSortable();
      init();
    },
  );

  onUnmounted(() => {
    disposeSortable();
  });
}
