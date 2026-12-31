import { mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ExportButton from '../export-button.vue';

const harness = vi.hoisted(() => ({
  buildExportFileName: vi.fn(
    (name: string, extension: string) => `${name}.${extension}`,
  ),
  exportBlob: vi.fn(),
  exportLoadingRef: null as null | { value: boolean },
  hasAccessByCodes: vi.fn(() => true),
  messageError: vi.fn(),
}));

vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: harness.hasAccessByCodes }),
}));

vi.mock('@/utils/file/export', async () => {
  const { ref } = await import('vue');
  harness.exportLoadingRef = ref(false);
  return {
    useBlobExport: () => ({
      buildExportFileName: harness.buildExportFileName,
      exportBlob: harness.exportBlob,
      exportLoading: harness.exportLoadingRef,
    }),
  };
});

vi.mock('@antdv-next/icons', () => {
  const icon = { name: 'Icon', setup: () => () => null };
  return { DownloadOutlined: icon };
});

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Button: {
      name: 'ButtonMock',
      props: ['disabled', 'icon', 'loading', 'type'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            {
              disabled: props.disabled,
              onClick: () => emit('click'),
            },
            slots.default?.(),
          );
      },
    },
    message: { error: harness.messageError },
  };
});

const AButton = defineComponent({
  name: 'AButton',
  props: ['disabled', 'icon', 'loading', 'type'],
  emits: ['click'],
  setup(props, { emit, slots }) {
    return () =>
      h(
        'button',
        {
          disabled: props.disabled,
          onClick: () => emit('click'),
        },
        slots.default?.(),
      );
  },
});

function mountButton(props: Record<string, unknown>) {
  return mount(ExportButton, {
    global: { components: { 'a-button': AButton } },
    props: props as any,
  });
}

describe('ExportButton', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    harness.hasAccessByCodes.mockReturnValue(true);
    if (harness.exportLoadingRef) {
      harness.exportLoadingRef.value = false;
    }
  });

  it('无权限时不渲染按钮', () => {
    harness.hasAccessByCodes.mockReturnValue(false);
    const wrapper = mountButton({
      api: vi.fn(),
      fileName: '角色数据',
      permission: ['system:role:export'],
    });
    expect(wrapper.find('button').exists()).toBe(false);
    expect(harness.hasAccessByCodes).toHaveBeenCalledWith([
      'system:role:export',
    ]);
  });

  it('点击后先取 params 再调用导出接口', async () => {
    const api = vi.fn();
    const params = vi.fn(async () => ({ keyword: 'ada' }));
    const wrapper = mountButton({ api, fileName: '角色数据', params });
    await wrapper.find('button').trigger('click');
    await vi.waitFor(() => expect(harness.exportBlob).toHaveBeenCalledTimes(1));
    expect(harness.exportBlob).toHaveBeenCalledWith({
      data: { keyword: 'ada' },
      fileName: '角色数据.xlsx',
    });
  });

  it('params 返回 null 时静默中止导出', async () => {
    const wrapper = mountButton({
      api: vi.fn(),
      fileName: '角色数据',
      params: async () => null,
    });
    await wrapper.find('button').trigger('click');
    expect(harness.exportBlob).not.toHaveBeenCalled();
    expect(harness.messageError).not.toHaveBeenCalled();
  });

  it('params 抛错时提示失败且不发起导出', async () => {
    const consoleError = vi
      .spyOn(console, 'error')
      .mockImplementation(() => undefined);
    const wrapper = mountButton({
      api: vi.fn(),
      fileName: '角色数据',
      params: async () => {
        throw new Error('校验失败');
      },
    });
    await wrapper.find('button').trigger('click');
    await vi.waitFor(() =>
      expect(harness.messageError).toHaveBeenCalledTimes(1),
    );
    expect(harness.exportBlob).not.toHaveBeenCalled();
    consoleError.mockRestore();
  });

  it('导出中禁用按钮并展示自定义文案', () => {
    if (harness.exportLoadingRef) {
      harness.exportLoadingRef.value = true;
    }
    const wrapper = mountButton({
      api: vi.fn(),
      disabled: true,
      fileName: '角色数据',
      text: '导出角色',
    });
    const button = wrapper.find('button');
    expect(button.text()).toBe('导出角色');
    expect(button.attributes('disabled')).toBeDefined();
  });
});
