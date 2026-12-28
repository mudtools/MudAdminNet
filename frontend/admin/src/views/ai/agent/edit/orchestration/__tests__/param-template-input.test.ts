import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { mount } from '@vue/test-utils';
import { nextTick } from 'vue';

import { Select } from 'antdv-next';
import { describe, expect, it, vi } from 'vitest';

import ParamTemplateInput from '../params/param-template-input.vue';

vi.mock('vue-i18n', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

function meta(): WorkflowParamMeta {
  return {
    key: 'template',
    kind: 'string',
    required: true,
    enumOptions: [],
    itemEnumOptions: [],
    multiline: true,
    rows: 4,
    raw: { type: 'string' },
  };
}

function mountInput(initial: string) {
  return mount(ParamTemplateInput, {
    props: {
      meta: meta(),
      params: { template: initial },
      nodeId: 'n1',
      nodes: [],
      edges: [],
    },
    global: { stubs: { Select: true } },
  });
}

describe('param-template-input 光标插入', () => {
  it('在 textarea 选区处插入变量并替换选中文本，插入后光标落在变量末尾', async () => {
    const wrapper = mountInput('hello world');
    const textarea = wrapper.find('textarea').element as HTMLTextAreaElement;
    textarea.setSelectionRange(6, 11);

    await wrapper
      .findComponent(Select)
      .vm.$emit('update:value', '{{sys.query}}');
    const emitted = wrapper.emitted('update:modelValue');
    expect(emitted?.at(-1)).toEqual(['hello {{sys.query}}']);
    expect(wrapper.findComponent(Select).props('value')).toBeNull();
    await wrapper.setProps({ params: { template: 'hello {{sys.query}}' } });
    await nextTick();
    expect(textarea.selectionStart).toBe('hello {{sys.query}}'.length);
    expect(textarea.selectionEnd).toBe('hello {{sys.query}}'.length);
  });

  it('空文本直接插入完整变量表达式', async () => {
    const wrapper = mountInput('');
    const textarea = wrapper.find('textarea').element as HTMLTextAreaElement;
    textarea.setSelectionRange(0, 0);

    await wrapper
      .findComponent(Select)
      .vm.$emit('update:value', '{{now.year}}');
    await nextTick();

    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual([
      '{{now.year}}',
    ]);
  });
});
