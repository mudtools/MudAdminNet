import type { SortableOptions } from 'sortablejs';
import type Sortable from 'sortablejs';

import { tryOnScopeDispose } from '@vueuse/core';

/**
 * 排序实例管理：初始化时创建，作用域销毁时自动释放，也可显式调用 destroySortable。
 * 每次 initializeSortable 会先销毁旧实例，避免重复初始化叠加监听。
 */
function useSortable<T extends HTMLElement>(
  sortableContainer: T,
  options: SortableOptions = {},
) {
  let sortable: null | Sortable = null;
  let disposed = false;
  let generation = 0;

  const destroySortable = () => {
    const current = sortable;
    sortable = null;
    current?.destroy();
  };

  const initializeSortable = async () => {
    if (disposed) {
      return null;
    }
    const token = ++generation;
    destroySortable();
    // 该构建产物无类型声明，保持字面量动态导入以便打包器按需分包
    const SortableModule = await import(
      // @ts-expect-error - sortablejs 子路径模块缺少类型声明
      'sortablejs/modular/sortable.complete.esm.js'
    );
    if (disposed || token !== generation) {
      return null;
    }
    const instance = (
      SortableModule as {
        default: { create: typeof Sortable.create };
      }
    ).default.create(sortableContainer, {
      animation: 300,
      delay: 400,
      delayOnTouchOnly: true,
      ...options,
    });
    if (disposed || token !== generation) {
      instance.destroy();
      return null;
    }
    sortable = instance;
    return sortable;
  };

  tryOnScopeDispose(() => {
    disposed = true;
    generation += 1;
    destroySortable();
  });

  return {
    destroySortable,
    initializeSortable,
  };
}

export { useSortable };

export type { Sortable };
