import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import RetrievalPage from '../retrieval/index.vue';

const api = vi.hoisted(() => ({
  aiKnowledgePreviewTargets: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('@/components/access', () => ({
  useAccess: () => ({
    hasAccessByCodes: (codes: string[]) => codes.includes('ai:knowledge:read'),
  }),
}));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => h('div', { class: name.toLowerCase() }, slots.default?.());
    },
  });
  return {
    Alert: passthrough('Alert', ['message', 'type']),
    Button: passthrough('Button', ['disabled', 'size', 'type']),
    Empty: {
      name: 'Empty',
      props: ['description'],
      setup(props: any) {
        return () => h('div', { class: 'empty' }, props.description);
      },
    },
    Select: {
      name: 'Select',
      props: ['mode', 'optionFilterProp', 'options', 'placeholder', 'value'],
      emits: ['change', 'update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h(
            'select',
            {
              class: 'select',
              onChange: (event: any) => {
                const value = event.target.value;
                emit('update:value', value ? [value] : []);
                emit('change', value ? [value] : []);
              },
            },
            (props.options ?? []).map((option: any) =>
              h(
                'option',
                {
                  disabled: option.disabled,
                  value: option.value,
                },
                option.label,
              ),
            ),
          );
      },
    },
    Spin: passthrough('Spin', ['spinning']),
    message: { error: vi.fn(), warning: vi.fn() },
  };
});

function stubWorkbench() {
  return {
    name: 'RecallWorkbench',
    props: ['canRead', 'showExport', 'targets'],
    template: '<div class="workbench" />',
  };
}

beforeEach(() => {
  vi.clearAllMocks();
  api.aiKnowledgePreviewTargets.mockResolvedValue([
    {
      code: 'KB001',
      enabled: true,
      embeddingModelUnavailable: false,
      id: '1',
      metadataSchemaJson: null,
      name: '制度库',
      readyCount: 3,
      rerankModelKey: null,
    },
    {
      code: 'KB002',
      enabled: false,
      embeddingModelUnavailable: false,
      id: '2',
      metadataSchemaJson: null,
      name: '停用库',
      readyCount: 0,
      rerankModelKey: null,
    },
  ]);
});

describe('召回测试页', () => {
  it('加载可测试库并在无库时给出空态提示', async () => {
    api.aiKnowledgePreviewTargets.mockResolvedValueOnce([]);
    const wrapper = mount(RetrievalPage, {
      global: { stubs: { RecallWorkbench: stubWorkbench() } },
    });
    await flushPromises();

    expect(wrapper.text()).toContain('暂无可测试的知识库');
  });

  it('停用库在选项中标注且不可选择', async () => {
    const wrapper = mount(RetrievalPage, {
      global: { stubs: { RecallWorkbench: stubWorkbench() } },
    });
    await flushPromises();

    const options = wrapper.findAll('option');
    const disabledOption = options.find((node) =>
      node.text().includes('停用库'),
    );
    expect(disabledOption?.attributes('disabled')).toBeDefined();
    expect(disabledOption?.text()).toContain('知识库已停用：停用库');
  });

  it('选中库后把启用状态与 schema 一并传给召回工作台', async () => {
    const wrapper = mount(RetrievalPage, {
      global: { stubs: { RecallWorkbench: stubWorkbench() } },
    });
    await flushPromises();

    await wrapper.find('select').setValue('1');
    await flushPromises();

    const workbench = wrapper.findComponent({ name: 'RecallWorkbench' });
    expect(workbench.props('targets')).toEqual([
      {
        enabled: true,
        id: '1',
        metadataSchemaJson: null,
        name: '制度库',
        readyCount: 3,
        rerankModelKey: null,
      },
    ]);
    expect(workbench.props('showExport')).toBe(true);
    expect(workbench.props('canRead')).toBe(true);
  });

  it('多库模式下同样开放导出入口（C2）', async () => {
    api.aiKnowledgePreviewTargets.mockResolvedValueOnce([
      {
        code: 'KB001',
        enabled: true,
        embeddingModelUnavailable: false,
        id: '1',
        metadataSchemaJson: null,
        name: '制度库',
        readyCount: 3,
        rerankModelKey: null,
      },
      {
        code: 'KB002',
        enabled: true,
        embeddingModelUnavailable: false,
        id: '2',
        metadataSchemaJson: null,
        name: '财务库',
        readyCount: 5,
        rerankModelKey: null,
      },
    ]);
    const wrapper = mount(RetrievalPage, {
      global: { stubs: { RecallWorkbench: stubWorkbench() } },
    });
    await flushPromises();

    // 测试替身未渲染真正的多选控件，直接触发 v-model 更新。
    await wrapper
      .findComponent({ name: 'Select' })
      .vm.$emit('update:value', ['1', '2']);
    await flushPromises();

    const workbench = wrapper.findComponent({ name: 'RecallWorkbench' });
    expect(workbench.props('showExport')).toBe(true);
    expect((workbench.props('targets') as unknown[]).length).toBe(2);
  });
});
