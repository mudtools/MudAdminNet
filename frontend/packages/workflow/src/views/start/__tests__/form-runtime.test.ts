import type { WorkflowFormRuntimeApi } from '../../api.js';

import { describe, expect, it, vi } from 'vitest';

const factories = vi.hoisted(() => {
  const created: Array<{
    callbacks: Array<(factory: unknown, app: unknown) => void>;
  }> = [];

  const createFactory = (
    inherited: Array<(factory: unknown, app: unknown) => void> = [],
  ) => {
    const runtime = {
      callbacks: [...inherited],
      component: vi.fn(),
      useApp: vi.fn((callback: (factory: unknown, app: unknown) => void) => {
        runtime.callbacks.push(callback);
      }),
    };
    created.push(runtime);
    return runtime;
  };

  const root = createFactory();
  Object.assign(root, {
    factory: vi.fn(() => createFactory(root.callbacks)),
  });

  return { createFactory, created, root };
});

vi.mock('@form-create/antdv-next', () => ({ default: factories.root }));
vi.mock('antdv-next', () => ({ default: { install: vi.fn() } }));

describe('共享表单运行时', () => {
  // 该用例会真实加载 form-create/antdv 组件注册图（含选择器控件），
  // 模块转换本身需数秒，全量并行执行时容易触碰默认 5s 超时，这里显式放宽。
  it('不同表单 API 使用独立 factory 且并发加载不串用注入', async () => {
    const { loadFormRuntime, workflowFormRuntimeKey } =
      await import('../form-runtime');
    const firstApi = { id: 'first' } as unknown as WorkflowFormRuntimeApi;
    const secondApi = { id: 'second' } as unknown as WorkflowFormRuntimeApi;

    const [first, second] = await Promise.all([
      loadFormRuntime(undefined, firstApi),
      loadFormRuntime(undefined, secondApi),
    ]);

    expect(first).not.toBe(second);
    expect(factories.created).toHaveLength(3);
    expect(await loadFormRuntime(undefined, firstApi)).toBe(first);

    const firstApp = { provide: vi.fn(), use: vi.fn() };
    const secondApp = { provide: vi.fn(), use: vi.fn() };
    const firstRuntime = factories.created[1];
    const secondRuntime = factories.created[2];
    expect(firstRuntime).toBeDefined();
    expect(secondRuntime).toBeDefined();
    for (const callback of firstRuntime?.callbacks ?? []) {
      callback(first, firstApp);
    }
    for (const callback of secondRuntime?.callbacks ?? []) {
      callback(second, secondApp);
    }

    expect(firstApp.provide).toHaveBeenCalledWith(
      workflowFormRuntimeKey,
      firstApi,
    );
    expect(secondApp.provide).toHaveBeenCalledWith(
      workflowFormRuntimeKey,
      secondApi,
    );
    expect(firstApp.provide).not.toHaveBeenCalledWith(
      workflowFormRuntimeKey,
      secondApi,
    );
  }, 30000);
});
