import type { FlowDocument } from '@mud/workflow/core';

import { flushPromises, shallowMount } from '@vue/test-utils';
import { nextTick, ref } from 'vue';

import { flowFormCategoryTree } from '@/api/workflow/form';
import {
  createEmptyDocument,
  deriveFieldDescriptor,
} from '@mud/workflow/core';
import { TextArea } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import FormDesignTab from '../FormDesignTab.vue';

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: vi.fn() }),
}));

vi.mock('@/api/workflow/form', () => ({
  flowFormCategoryTree: vi.fn(),
  flowFormVersion: vi.fn(),
}));

vi.mock('../composables/use-flow-editor', () => ({
  useFlowEditor: () => editor,
}));

const document = ref<FlowDocument>(createEmptyDocument());
const editor = {
  commit: vi.fn((mutator: (draft: FlowDocument) => void) => {
    mutator(document.value);
  }),
  document,
};

function createWrapper() {
  document.value = createEmptyDocument();
  document.value.formBinding = {
    kind: 'BUSINESS',
    route: 'system/process/approve',
  };
  editor.commit.mockClear();
  return shallowMount(FormDesignTab);
}

function applyButton(wrapper: ReturnType<typeof createWrapper>) {
  const button = wrapper
    .findAll('button')
    .find((item) => item.text().includes('应用描述符'));
  if (!button) throw new Error('未找到应用描述符按钮');
  return button;
}

describe('FormDesignTab', () => {
  beforeEach(() => {
    vi.mocked(flowFormCategoryTree).mockResolvedValue([]);
  });

  it('非法业务描述符显示错误且不写入设计快照', async () => {
    const wrapper = createWrapper();
    await flushPromises();
    wrapper.findComponent(TextArea).vm.$emit('update:value', '{');
    await nextTick();

    await applyButton(wrapper).trigger('click');

    expect(wrapper.text()).toContain('业务表单描述符不是合法 JSON');
    expect(editor.commit).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it('合法业务描述符校验通过后写入开始节点快照', async () => {
    const wrapper = createWrapper();
    await flushPromises();
    const descriptor = {
      engine: 'business-descriptor' as const,
      fields: [
        deriveFieldDescriptor({
          field: 'amount',
          title: '金额',
          type: 'inputNumber',
        }),
      ],
      route: 'system/process/approve',
      schemaVersion: 1 as const,
    };
    wrapper
      .findComponent(TextArea)
      .vm.$emit('update:value', JSON.stringify(descriptor));
    await nextTick();

    await applyButton(wrapper).trigger('click');

    expect(editor.commit).toHaveBeenCalledOnce();
    expect(document.value.startExt?.BusinessFormDescriptor).toEqual(descriptor);
    expect(wrapper.text()).not.toContain('业务表单描述符不是合法 JSON');
    wrapper.unmount();
  });
});
