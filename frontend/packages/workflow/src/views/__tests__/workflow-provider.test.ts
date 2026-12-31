import type { WorkflowViewContext } from '../api.js';

import { mount } from '@vue/test-utils';
import { defineComponent, h, inject } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import { workflowContextKey } from '../context.js';
import WorkflowProvider from '../WorkflowProvider.vue';

const ProviderConsumer = defineComponent({
  name: 'ProviderConsumer',
  setup() {
    const context = inject(workflowContextKey);
    if (!context) throw new Error('上下文未注入');
    return () =>
      h('div', [
        h(
          'span',
          { class: 'api' },
          (context.api.start as unknown as { name?: string }).name ?? '',
        ),
        h('span', { class: 'namespace' }, context.namespace ?? ''),
      ]);
  },
});

function apiWith(name: string) {
  return { start: { name } } as unknown as WorkflowViewContext['api'];
}

describe('工作流上下文提供者', () => {
  it('宿主替换 api 与命名空间后，注入上下文读取到最新值', async () => {
    const wrapper = mount(WorkflowProvider, {
      props: { api: apiWith('first'), namespace: 'biz' },
      slots: { default: () => h(ProviderConsumer) },
    });
    expect(wrapper.find('.api').text()).toBe('first');
    expect(wrapper.find('.namespace').text()).toBe('biz');

    await wrapper.setProps({ api: apiWith('second'), namespace: 'admin' });

    expect(wrapper.find('.api').text()).toBe('second');
    expect(wrapper.find('.namespace').text()).toBe('admin');
  });

  it('未注入跳转回调时上下文不暴露对应入口，注入后透传参数', async () => {
    const wrapper = mount(WorkflowProvider, {
      props: { api: apiWith('a') },
      slots: { default: () => h(ProviderConsumer) },
    });
    expect(wrapper.find('.namespace').text()).toBe('workflow');

    const openTaskList = vi.fn();
    const openOnlineStart = vi.fn();
    await wrapper.setProps({ openOnlineStart, openTaskList });

    const provided = (
      wrapper.vm.$ as unknown as {
        provides: Record<symbol, WorkflowViewContext>;
      }
    ).provides[workflowContextKey as symbol];
    if (!provided) throw new Error('上下文未提供');
    provided.openTaskList?.('waiting');
    provided.openOnlineStart?.('9007199254740992');
    expect(openTaskList).toHaveBeenCalledWith('waiting');
    expect(openOnlineStart).toHaveBeenCalledWith('9007199254740992');
  });

  it('hasAccess 缺省返回 false，提供后按入参调用', async () => {
    const hasAccess = vi.fn((codes: string[]) =>
      codes.includes('workflow:task:edit'),
    );
    const wrapper = mount(WorkflowProvider, {
      props: { api: apiWith('a'), hasAccess },
      slots: { default: () => h('div') },
    });
    const provided = (
      wrapper.vm.$ as unknown as {
        provides: Record<symbol, WorkflowViewContext>;
      }
    ).provides[workflowContextKey as symbol];
    if (!provided) throw new Error('上下文未提供');

    expect(provided.hasAccess(['workflow:task:edit'])).toBe(true);
    expect(hasAccess).toHaveBeenCalledWith(['workflow:task:edit']);

    await wrapper.setProps({ hasAccess: undefined });
    expect(provided.hasAccess(['workflow:task:edit'])).toBe(false);
  });
});
