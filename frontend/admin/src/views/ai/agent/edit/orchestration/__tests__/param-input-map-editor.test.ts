import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { mount } from '@vue/test-utils';

import { Input, Select } from 'antdv-next';
import { describe, expect, it, vi } from 'vitest';

import ParamInputMapEditor from '../params/param-input-map-editor.vue';

vi.mock('vue-i18n', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

const meta = {
  key: 'inputMap',
  kind: 'object',
  required: false,
  enumOptions: [],
  itemEnumOptions: [],
  multiline: false,
  raw: { type: 'object' },
} satisfies WorkflowParamMeta;

const nodes = [
  { nodeId: 'n1', name: 'N1', type: 'LLM' },
  { nodeId: 'n2', name: 'N2', type: 'LLM' },
  { nodeId: 'target', name: 'Target', type: 'LLM' },
  { nodeId: 'far', name: 'Far', type: 'LLM' },
] as never[];

const edges = [
  { from: 'n1', to: 'target', kind: 'sequential' },
  { from: 'n2', to: 'target', kind: 'sequential' },
  { from: 'far', to: 'n1', kind: 'sequential' },
] as never[];

function mountEditor(initial: Record<string, string> = {}) {
  return mount(ParamInputMapEditor, {
    props: {
      meta,
      params: { inputMap: initial },
      nodeId: 'target',
      nodes,
      edges,
    },
    global: { stubs: { Input: true, Select: true } },
  });
}

describe('param-input-map-editor', () => {
  it('上游候选仅来自直连入边来源，不含隔代祖先或自身', () => {
    const wrapper = mountEditor({ a: 'n1' });
    const upstreamSelect = wrapper.findAllComponents(Select)[0];
    const options = upstreamSelect?.props('options') as Array<{
      value: string;
    }>;
    expect(options.map((item) => item.value).sort()).toEqual(['n1', 'n2']);
  });

  it('别名与上游齐全后回写映射；非法别名不写入并展示错误', async () => {
    const wrapper = mountEditor();
    await wrapper.findAll('a-button').at(-1)?.trigger('click');

    await wrapper.findComponent(Select).vm.$emit('update:value', 'n1');
    await wrapper.findComponent(Input).vm.$emit('update:value', 'sys');
    expect(wrapper.text()).toContain('pages.ai.agent.paramAliasInvalid');
    const lastAfterInvalid = wrapper.emitted('update:modelValue')?.at(-1)?.[0];
    expect(lastAfterInvalid ?? {}).not.toHaveProperty('sys');

    await wrapper.findComponent(Input).vm.$emit('update:value', 'userInput');
    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual([
      { userInput: 'n1' },
    ]);
  });

  it('重命名别名移除旧键，删除行移除对应映射', async () => {
    const wrapper = mountEditor({ oldAlias: 'n1', keep: 'n2' });
    const inputs = wrapper.findAllComponents(Input);
    await inputs[0]?.vm.$emit('update:value', 'newAlias');
    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual([
      { newAlias: 'n1', keep: 'n2' },
    ]);

    await wrapper.findAll('a-button').at(0)?.trigger('click');
    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual([
      { keep: 'n2' },
    ]);
  });
});
