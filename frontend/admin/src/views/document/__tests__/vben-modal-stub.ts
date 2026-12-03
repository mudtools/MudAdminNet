import { defineComponent } from 'vue';

import { vi } from 'vitest';

export interface VbenModalApiStub {
  close: ReturnType<typeof vi.fn>;
  getData: ReturnType<typeof vi.fn>;
  lock: ReturnType<typeof vi.fn>;
  modalLoading: ReturnType<typeof vi.fn>;
  open: ReturnType<typeof vi.fn>;
  setData: ReturnType<typeof vi.fn>;
}

export interface VbenModalInstanceStub {
  api: VbenModalApiStub;
  options: Record<string, any>;
}

/**
 * 文档模块页面测试用的 useVbenModal 桩。
 *
 * 页面只负责打开弹窗与传参，这里记录每次创建顺序与调用参数，
 * 不渲染真实对话框；对话框内部行为由各自的弹窗测试覆盖。
 */
export function createVbenModalStub(instances: VbenModalInstanceStub[]) {
  return (options: Record<string, any> = {}) => {
    const api: VbenModalApiStub = {
      close: vi.fn(async () => undefined),
      getData: vi.fn(() => ({})),
      lock: vi.fn(),
      modalLoading: vi.fn(),
      open: vi.fn(),
      setData: vi.fn(),
    };
    instances.push({ api, options });
    const ModalStub = defineComponent({
      name: 'VbenModalStub',
      setup: () => () => null,
    });
    return [ModalStub, api] as const;
  };
}
