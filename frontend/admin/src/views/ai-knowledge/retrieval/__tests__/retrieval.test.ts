import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import RetrievalPage from '../index.vue';

const api = vi.hoisted(() => ({
  aiKnowledgeLimits: vi.fn(),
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
  api.aiKnowledgeLimits.mockResolvedValue({
    allowedExtensions: ['.pdf'],
    defaultThreshold: 0.2,
    defaultTopK: 5,
    maxDocumentBytes: 10_000_000,
    maxPreviewTargets: 20,
  });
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
    {
      code: 'KB003',
      enabled: true,
      embeddingModelUnavailable: true,
      id: '3',
      metadataSchemaJson: null,
      name: '模型失效库',
      readyCount: 2,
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
        embeddingModelUnavailable: false,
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

  it('向量模型不可用的库禁选并在选项中标注', async () => {
    const wrapper = mount(RetrievalPage, {
      global: { stubs: { RecallWorkbench: stubWorkbench() } },
    });
    await flushPromises();

    const options = wrapper.findAll('option');
    const modelMissing = options.find((node) =>
      node.text().includes('模型失效库'),
    );
    expect(modelMissing?.attributes('disabled')).toBeDefined();
    expect(modelMissing?.text()).toContain('向量模型不可用');
  });

  it('超过上限的选择被明确拒绝并回滚，不静默截断', async () => {
    const wrapper = mount(RetrievalPage, {
      global: { stubs: { RecallWorkbench: stubWorkbench() } },
    });
    await flushPromises();

    // 先选中一个合法值，建立“最近一次合法选择”快照。
    await wrapper.find('select').setValue('1');
    await flushPromises();

    const overflow = Array.from({ length: 21 }, (_, index) =>
      String(index + 1),
    );
    await wrapper
      .findComponent({ name: 'Select' })
      .vm.$emit('update:value', overflow);
    await wrapper
      .findComponent({ name: 'Select' })
      .vm.$emit('change', overflow);
    await flushPromises();

    const workbench = wrapper.findComponent({ name: 'RecallWorkbench' });
    expect((workbench.props('targets') as unknown[]).length).toBe(1);
  });

  it('就绪数为 0 的库在选项中标注「暂无就绪文档」', async () => {
    api.aiKnowledgePreviewTargets.mockResolvedValueOnce([
      {
        code: 'KB009',
        enabled: true,
        embeddingModelUnavailable: false,
        id: '9',
        metadataSchemaJson: null,
        name: '空索引库',
        readyCount: 0,
        rerankModelKey: null,
      },
    ]);
    const wrapper = mount(RetrievalPage, {
      global: { stubs: { RecallWorkbench: stubWorkbench() } },
    });
    await flushPromises();

    const option = wrapper
      .findAll('option')
      .find((node) => node.text().includes('空索引库'));
    expect(option?.text()).toContain('暂无就绪文档');
    // 未就绪不等于不可测：仅提示，不禁选。
    expect(option?.attributes('disabled')).toBeUndefined();
  });

  it('左栏提供手动刷新入口，成功态也可重新拉取库列表', async () => {
    const wrapper = mount(RetrievalPage, {
      global: { stubs: { RecallWorkbench: stubWorkbench() } },
    });
    await flushPromises();
    expect(api.aiKnowledgePreviewTargets).toHaveBeenCalledTimes(1);

    // Button 测试替身渲染为 div.button（passthrough），按 class 查找。
    const reload = wrapper
      .findAll('.button')
      .find((node) => node.text() === '重新加载');
    if (!reload) {
      throw new Error('未找到重新加载按钮');
    }
    await reload.trigger('click');
    await flushPromises();
    expect(api.aiKnowledgePreviewTargets).toHaveBeenCalledTimes(2);
  });

  it('列表加载失败时展示错误态与重试入口，而不是业务空态', async () => {
    api.aiKnowledgePreviewTargets.mockRejectedValueOnce(new Error('boom'));
    const wrapper = mount(RetrievalPage, {
      global: { stubs: { RecallWorkbench: stubWorkbench() } },
    });
    await flushPromises();

    expect(wrapper.text()).toContain('可测试知识库列表加载失败');
    expect(wrapper.text()).not.toContain('暂无可测试的知识库');
    expect(wrapper.text()).toContain('重新加载');
  });
});
