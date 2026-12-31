import { mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ApiSwitch from '../api-switch.vue';

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Switch: {
      name: 'SwitchMock',
      props: ['checked', 'disabled', 'loading'],
      emits: ['change'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              class: 'switch-mock',
              'data-loading': String(Boolean(props.loading)),
              onClick: () => emit('change', !props.checked, new Event('click')),
            },
            slots.default?.(),
          );
      },
    },
  };
});

const confirmMock = vi.fn();
const messageMock = { error: vi.fn(), success: vi.fn() };

beforeEach(() => {
  vi.clearAllMocks();
  (window as any).modal = { confirm: confirmMock };
  (window as any).message = messageMock;
});

function mountSwitch(props: Record<string, unknown> = {}) {
  return mount(ApiSwitch, {
    props: {
      api: vi.fn(async () => undefined),
      value: false,
      ...props,
    },
  });
}

describe('ApiSwitch', () => {
  it('更新失败时回滚状态并提示错误', async () => {
    const api = vi.fn(async () => {
      throw new Error('boom');
    });
    const wrapper = mountSwitch({ api });
    await wrapper.find('.switch-mock').trigger('click');
    await Promise.resolve();
    await Promise.resolve();

    expect(api).toHaveBeenCalledWith(true);
    expect(messageMock.error).toHaveBeenCalledTimes(1);
    expect(wrapper.emitted('update:value')?.[0]).toEqual([true]);
    expect(wrapper.emitted('update:value')?.[1]).toEqual([false]);
    expect(wrapper.emitted('reload')).toBeUndefined();
  });

  it('更新进行中重复点击被忽略，只发起一次请求', async () => {
    let resolveApi: (() => void) | undefined;
    const api = vi.fn(
      () =>
        new Promise<void>((resolve) => {
          resolveApi = resolve;
        }),
    );
    const wrapper = mountSwitch({ api });
    const button = wrapper.find('.switch-mock');
    await button.trigger('click');
    await button.trigger('click');

    expect(api).toHaveBeenCalledTimes(1);
    resolveApi?.();
    await Promise.resolve();
    expect(wrapper.emitted('reload')).toHaveLength(1);
  });

  it('confirm 开启时确认取消恢复原状态，确认后提交', async () => {
    let dialogOptions: any;
    confirmMock.mockImplementation((options) => {
      dialogOptions = options;
    });
    const api = vi.fn(async () => undefined);
    const wrapper = mountSwitch({ api, confirm: true });

    await wrapper.find('.switch-mock').trigger('click');
    expect(confirmMock).toHaveBeenCalledTimes(1);
    expect(dialogOptions.content).toBe('确认要更新状态吗？');
    expect(api).not.toHaveBeenCalled();

    dialogOptions.onCancel();
    await Promise.resolve();
    expect(wrapper.emitted('update:value')?.at(-1)).toEqual([false]);
    expect(api).not.toHaveBeenCalled();

    confirmMock.mockClear();
    dialogOptions = undefined;
    await wrapper.find('.switch-mock').trigger('click');
    expect(confirmMock).toHaveBeenCalledTimes(1);
    await dialogOptions.onOk();
    expect(api).toHaveBeenCalledWith(true);
    expect(wrapper.emitted('reload')).toHaveLength(1);
  });

  it('确认弹窗未关闭前再次点击不重复弹出', async () => {
    confirmMock.mockImplementation(() => undefined);
    const api = vi.fn(async () => undefined);
    const wrapper = mountSwitch({ api, confirm: true });

    await wrapper.find('.switch-mock').trigger('click');
    await wrapper.find('.switch-mock').trigger('click');
    expect(confirmMock).toHaveBeenCalledTimes(1);
    expect(api).not.toHaveBeenCalled();
  });
});
