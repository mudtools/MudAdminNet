import type { AgentDraftContextValue } from '../../../composables/agent-draft-context';
import type { WorkflowParamMeta } from '../../../composables/workflow-param-schema';

import { mount } from '@vue/test-utils';

import { Collapse, Select, Switch } from 'antdv-next';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { AGENT_DRAFT_CONTEXT_KEY } from '../../../composables/agent-draft-context';
import { readWorkflowParamMetas } from '../../../composables/workflow-param-schema';
import ParamFieldRenderer from '../params/param-field-renderer.vue';
import ParamJsonSchemaEditor from '../params/param-json-schema-editor.vue';
import ParamPrimitiveField from '../params/param-primitive-field.vue';
import ParamRetryPolicyEditor from '../params/param-retry-policy-editor.vue';
import WorkflowParamForm from '../params/workflow-param-form.vue';

vi.mock('vue-i18n', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

const context = {
  t: (key: string) => key,
  form: {},
  draft: { currentAgentId: { value: '1' } },
  options: {
    chatModelList: { value: [] },
    rerankModelOptions: { value: [] },
    subAgents: { value: [] },
    mcpServers: { value: [] },
    optionsReady: { value: true },
  },
} as unknown as AgentDraftContextValue;

const formSchema = {
  properties: {
    temperature: { type: 'number', 'x-ui': { group: 'sampling' } },
    retryPolicy: {
      type: 'object',
      'x-ui': { widget: 'retry-policy', group: 'retry' },
    },
    modelKey: { type: 'string', 'x-ui': { group: 'basic' } },
    toolMode: {
      type: 'string',
      default: 'whitelist',
      'x-ui': { group: 'basic' },
    },
    toolNames: {
      type: 'array',
      items: { type: 'string' },
      'x-ui': {
        widget: 'tool-select',
        group: 'basic',
        visibleWhen: { param: 'toolMode', in: ['whitelist'] },
      },
    },
    topP: { type: 'number', 'x-ui': { group: 'io' } },
  },
  type: 'object',
};

function mountForm(modelValue: Record<string, unknown> = {}) {
  return mount(WorkflowParamForm, {
    props: { schema: formSchema, modelValue },
    global: {
      provide: { [AGENT_DRAFT_CONTEXT_KEY as symbol]: context },
    },
  });
}

describe('ParamFieldRenderer 与 WorkflowParamForm', () => {
  it('未知 widget 回退到基础控件渲染', () => {
    const meta = {
      key: 'mystery',
      kind: 'string',
      required: false,
      widget: 'future-widget' as WorkflowParamMeta['widget'],
      enumOptions: [],
      itemEnumOptions: [],
      multiline: false,
      raw: { type: 'string' },
    } satisfies WorkflowParamMeta;

    const wrapper = mount(ParamFieldRenderer, {
      props: { meta, params: {} },
      global: {
        provide: { [AGENT_DRAFT_CONTEXT_KEY as symbol]: context },
      },
    });
    expect(wrapper.findComponent(ParamPrimitiveField).exists()).toBe(true);
  });

  it('items.enum 数组渲染多选下拉而不是 tags 输入', () => {
    const meta = readWorkflowParamMetas({
      properties: {
        retryOn: {
          type: 'array',
          items: { type: 'string', enum: ['NODE_TIMEOUT', 'NODE_FAILED'] },
        },
      },
    })[0];
    expect(meta).toBeTruthy();
    const wrapper = mount(ParamFieldRenderer, {
      props: { meta: meta as WorkflowParamMeta, params: {} },
      global: {
        provide: { [AGENT_DRAFT_CONTEXT_KEY as symbol]: context },
      },
    });
    const modes = wrapper
      .findAllComponents(Select)
      .map((item) => item.props('mode'));
    expect(modes).toContain('multiple');
    expect(modes).not.toContain('tags');
  });

  it('visibleWhen 隐藏时不渲染字段且不清空已配置的 params', () => {
    const params = { toolMode: 'none', toolNames: ['search'], modelKey: 'm1' };
    const wrapper = mountForm(params);
    const toolNamesMeta = readWorkflowParamMetas(formSchema).find(
      (item) => item.key === 'toolNames',
    );
    expect(wrapper.text()).not.toContain('toolNames *');
    expect(toolNamesMeta && wrapper.props('modelValue')?.toolNames).toEqual([
      'search',
    ]);
    expect(wrapper.emitted('update:modelValue')).toBeUndefined();
    expect(params.toolNames).toEqual(['search']);
  });

  it('分组默认只展开 basic，子组件清空参数时父级 update:modelValue 移除该键', async () => {
    const wrapper = mountForm({
      structuredOutput: { type: 'object' },
      retryPolicy: { maxAttempts: 2 },
    });
    const collapse = wrapper.findComponent(Collapse);
    expect(collapse.props('activeKey')).toEqual(['basic']);
    expect(wrapper.find('[data-param-key="modelKey"]').exists()).toBe(true);

    const clearSchema = mount(ParamJsonSchemaEditor, {
      props: {
        meta: {
          key: 'structuredOutput',
          kind: 'object',
          required: false,
          widget: 'json-schema-editor',
          enumOptions: [],
          itemEnumOptions: [],
          multiline: false,
          raw: {},
        },
        params: { structuredOutput: { type: 'object' } },
      },
      global: { provide: { [AGENT_DRAFT_CONTEXT_KEY as symbol]: context } },
    });
    await clearSchema.findComponent(Switch).vm.$emit('update:checked', false);
    expect(clearSchema.emitted('update:modelValue')?.at(-1)).toEqual([
      undefined,
    ]);

    const form = mountForm({ modelKey: 'm1', retryPolicy: { maxAttempts: 2 } });
    await (
      form.vm as unknown as { focusParam: (key: string) => Promise<boolean> }
    ).focusParam('retryPolicy');
    const retryEditor = form.findComponent(ParamRetryPolicyEditor);
    await retryEditor.vm.$emit('update:modelValue', undefined);
    const emitted = form.emitted('update:modelValue')?.at(-1)?.[0] as Record<
      string,
      unknown
    >;
    expect('retryPolicy' in emitted).toBe(false);
    expect(emitted.modelKey).toBe('m1');
  });

  it('focusParam 展开折叠分组、滚动定位并高亮目标参数', async () => {
    Element.prototype.scrollIntoView =
      Element.prototype.scrollIntoView ?? vi.fn();
    const scrollSpy = vi
      .spyOn(Element.prototype, 'scrollIntoView')
      .mockImplementation(() => {});
    const wrapper = mountForm();
    const api = wrapper.vm as unknown as {
      focusParam: (key: string) => Promise<boolean>;
    };

    const found = await api.focusParam('retryPolicy');
    expect(found).toBe(true);
    await wrapper.vm.$nextTick();

    expect(wrapper.findComponent(Collapse).props('activeKey')).toEqual([
      'basic',
      'retry',
    ]);
    const target = wrapper.find('[data-param-key="retryPolicy"]');
    expect(target.classes()).toContain('ring-primary');
    expect(scrollSpy).toHaveBeenCalled();

    expect(await api.focusParam('notExistent')).toBe(false);
    wrapper.unmount();
    scrollSpy.mockRestore();
  });
});

afterEach(() => {
  vi.restoreAllMocks();
});
