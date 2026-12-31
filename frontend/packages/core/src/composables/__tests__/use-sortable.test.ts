import type { SortableOptions } from 'sortablejs';

import { effectScope } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import { useSortable } from '../use-sortable';

vi.mock('sortablejs/modular/sortable.complete.esm.js', () => ({
  default: {
    create: vi.fn(),
  },
}));

describe('useSortable', () => {
  it('should call Sortable.create with the correct options', async () => {
    // Create a mock element
    const mockElement = document.createElement('div') as HTMLDivElement;

    // Define custom options
    const customOptions: SortableOptions = {
      group: 'test-group',
      sort: false,
    };

    // Use the useSortable function
    const { initializeSortable } = useSortable(mockElement, customOptions);

    // Initialize sortable
    await initializeSortable();

    // Import sortablejs to access the mocked create function
    const Sortable =
      // @ts-expect-error - 该子路径模块缺少类型声明
      await import('sortablejs/modular/sortable.complete.esm.js');

    // Verify that Sortable.create was called with the correct parameters
    expect(Sortable.default.create).toHaveBeenCalledTimes(1);
    expect(Sortable.default.create).toHaveBeenCalledWith(
      mockElement,
      expect.objectContaining({
        animation: 300,
        delay: 400,
        delayOnTouchOnly: true,
        ...customOptions,
      }),
    );
  });

  it('重复初始化会销毁旧实例，作用域销毁时自动释放', async () => {
    const mockElement = document.createElement('div') as HTMLDivElement;
    const Sortable =
      // @ts-expect-error - 该子路径模块缺少类型声明
      await import('sortablejs/modular/sortable.complete.esm.js');
    const createMock = vi.mocked(Sortable.default.create);
    const destroyFirst = vi.fn();
    const destroySecond = vi.fn();
    createMock
      .mockReturnValueOnce({ destroy: destroyFirst } as never)
      .mockReturnValueOnce({ destroy: destroySecond } as never);

    const scope = effectScope();
    const api = scope.run(() => useSortable(mockElement));
    if (!api) {
      throw new Error('scope 未执行');
    }

    await api.initializeSortable();
    expect(destroyFirst).not.toHaveBeenCalled();

    await api.initializeSortable();
    expect(destroyFirst).toHaveBeenCalledTimes(1);
    expect(destroySecond).not.toHaveBeenCalled();

    scope.stop();
    expect(destroySecond).toHaveBeenCalledTimes(1);

    // 显式销毁幂等，不重复调用
    api.destroySortable();
    expect(destroySecond).toHaveBeenCalledTimes(1);
  });

  it('作用域销毁后不再创建实例，进行中的初始化被取消', async () => {
    const mockElement = document.createElement('div') as HTMLDivElement;
    const Sortable =
      // @ts-expect-error - 该子路径模块缺少类型声明
      await import('sortablejs/modular/sortable.complete.esm.js');
    const createMock = vi.mocked(Sortable.default.create);
    createMock.mockClear();

    const scope = effectScope();
    const api = scope.run(() => useSortable(mockElement));
    if (!api) {
      throw new Error('scope 未执行');
    }

    const pending = api.initializeSortable();
    scope.stop();

    await expect(pending).resolves.toBeNull();
    expect(createMock).not.toHaveBeenCalled();
    await expect(api.initializeSortable()).resolves.toBeNull();
    expect(createMock).not.toHaveBeenCalled();
  });
});
