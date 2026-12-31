import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { workflowContextKey } from '../../context.js';
import StartFlowPreview from '../components/StartFlowPreview.vue';

const preview = vi.hoisted(() => vi.fn());

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(props: any, { slots }: any) {
      return () =>
        h('div', { class: name }, [props.message, slots.default?.()]);
    },
  });
  return {
    Alert: passthrough('AntAlert', ['message']),
    Modal: {
      name: 'AntModal',
      props: ['open', 'title'],
      setup(props: any, { slots }: any) {
        return () =>
          props.open ? h('div', { class: 'modal' }, slots.default?.()) : null;
      },
    },
    Spin: passthrough('AntSpin'),
  };
});
vi.mock('../../preview/FlowPreviewList.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'FlowPreviewList',
      props: ['document', 'resolveHandlerNames', 'statusText'],
      setup() {
        return () => h('div', { class: 'preview-list' });
      },
    },
  };
});

function mountPreview(open = true) {
  return mount(StartFlowPreview, {
    props: { definitionId: '9007199254740992', open },
    global: {
      provide: {
        [workflowContextKey as symbol]: {
          api: { form: { resolveHandlers: vi.fn() }, start: { preview } },
          hasAccess: () => true,
        },
      },
      stubs: { Teleport: true },
    },
  });
}

const definition = {
  flowCode: 'expense_flow',
  nodes: [],
};

beforeEach(() => {
  vi.clearAllMocks();
});

describe('发起前流程预览', () => {
  it('打开时加载预览，关闭后忽略迟到的响应', async () => {
    let resolvePreview!: (value: unknown) => void;
    preview.mockReturnValueOnce(
      new Promise((resolve) => {
        resolvePreview = resolve;
      }),
    );
    const wrapper = mountPreview();
    await flushPromises();
    expect(preview).toHaveBeenCalledWith('9007199254740992');

    await wrapper.setProps({ open: false });
    resolvePreview(definition);
    await flushPromises();

    expect(wrapper.find('.preview-list').exists()).toBe(false);
  });

  it('请求失败时展示错误文案，重开后重新请求', async () => {
    preview.mockRejectedValueOnce(new Error('预览服务不可用'));
    const wrapper = mountPreview();
    await flushPromises();
    expect(wrapper.text()).toContain('预览服务不可用');

    preview.mockResolvedValueOnce(definition);
    await wrapper.setProps({ open: false });
    await wrapper.setProps({ open: true });
    await flushPromises();
    expect(wrapper.find('.preview-list').exists()).toBe(true);
    expect(preview).toHaveBeenCalledTimes(2);
  });
});
