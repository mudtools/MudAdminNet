import type { VueWrapper } from '@vue/test-utils';

import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import RetrievalPage from '../index.vue';

const api = vi.hoisted(() => ({
  aiKnowledgeLimits: vi.fn(),
  aiKnowledgePreviewTargets: vi.fn(),
}));
/** 页面的超限拒绝、加载失败都经 antdv message 反馈，需可断言。 */
const messageApi = vi.hoisted(() => ({ error: vi.fn(), warning: vi.fn() }));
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
    AutoComplete: passthrough('AutoComplete', ['placeholder', 'value']),
    Button: passthrough('Button', ['disabled', 'size', 'type']),
    Cascader: passthrough('Cascader', ['options', 'placeholder', 'value']),
    Checkbox: passthrough('Checkbox', ['checked', 'disabled']),
    Empty: {
      name: 'Empty',
      props: ['description'],
      setup(props: any) {
        return () => h('div', { class: 'empty' }, props.description);
      },
    },
    Input: passthrough('Input', ['placeholder', 'value']),
    InputNumber: passthrough('InputNumber', ['placeholder', 'value']),
    InputPassword: passthrough('InputPassword', ['placeholder', 'value']),
    Mentions: passthrough('Mentions', ['options', 'placeholder', 'value']),
    Select: passthrough('Select', ['mode', 'options', 'placeholder', 'value']),
    SpaceCompact: passthrough('SpaceCompact'),
    Spin: passthrough('Spin', ['spinning']),
    Tag: passthrough('Tag', ['color']),
    TextArea: passthrough('TextArea', ['placeholder', 'value']),
    TreeSelect: passthrough('TreeSelect', ['options', 'placeholder', 'value']),
    message: messageApi,
  };
});

function stubWorkbench() {
  return {
    name: 'RecallWorkbench',
    props: ['canRead', 'showExport', 'targets'],
    template: '<div class="workbench" />',
  };
}

/** 左栏为卡片列表面板：按「知识库名」定位单张卡片，不依赖非语义的 DOM 层级。 */
function cardByName(wrapper: VueWrapper, name: string) {
  const card = wrapper
    .findAll('div.rounded-md')
    .find((node) => node.find('.truncate').text() === name);
  if (!card) {
    throw new Error(`未找到知识库卡片：${name}`);
  }
  return card;
}

/** 页面用 `a-button` 全局组件承载刷新入口，测试需显式注册才能解析。 */
const AButtonStub = defineComponent({
  name: 'AButton',
  setup(_props, { slots }) {
    return () =>
      h(
        'button',
        { class: 'a-button-stub', type: 'button' },
        slots.default?.(),
      );
  },
});

function mountPage() {
  return mount(RetrievalPage, {
    global: {
      components: { AButton: AButtonStub },
      stubs: { RecallWorkbench: stubWorkbench() },
    },
  });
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
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.text()).toContain('暂无可测试的知识库');
  });

  it('停用库卡片标注停用并禁选', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const card = cardByName(wrapper, '停用库');
    expect(card.text()).toContain('停用');
    // 禁选原因通过 title 悬停提示给出。
    expect(card.attributes('title')).toContain('知识库已停用：停用库');
    expect(card.classes()).toContain('cursor-not-allowed');

    await card.trigger('click');
    await flushPromises();
    expect(wrapper.find('.workbench').exists()).toBe(false);
  });

  it('选中库后把启用状态与 schema 一并传给召回工作台', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await cardByName(wrapper, '制度库').trigger('click');
    await flushPromises();

    const workbench = wrapper.findComponent({ name: 'RecallWorkbench' });
    expect(workbench.props('targets')).toEqual([
      {
        embeddingModelUnavailable: false,
        enabled: true,
        id: '1',
        metadataSchemaJson: null,
        name: '制度库',
        queryExpansionEnabled: false,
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
    const wrapper = mountPage();
    await flushPromises();

    await cardByName(wrapper, '制度库').trigger('click');
    await cardByName(wrapper, '财务库').trigger('click');
    await flushPromises();

    const workbench = wrapper.findComponent({ name: 'RecallWorkbench' });
    expect(workbench.props('showExport')).toBe(true);
    expect((workbench.props('targets') as unknown[]).length).toBe(2);
  });

  it('向量模型不可用的库禁选并在卡片上标注', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const card = cardByName(wrapper, '模型失效库');
    expect(card.text()).toContain('向量模型不可用');
    expect(card.classes()).toContain('cursor-not-allowed');

    await card.trigger('click');
    await flushPromises();
    expect(wrapper.find('.workbench').exists()).toBe(false);
  });

  it('超过上限的选择被明确拒绝并回滚，不静默截断', async () => {
    api.aiKnowledgePreviewTargets.mockResolvedValueOnce(
      Array.from({ length: 21 }, (_, index) => ({
        code: `KB${index + 1}`,
        embeddingModelUnavailable: false,
        enabled: true,
        id: String(index + 1),
        metadataSchemaJson: null,
        name: `知识库${index + 1}`,
        readyCount: 1,
        rerankModelKey: null,
      })),
    );
    const wrapper = mountPage();
    await flushPromises();

    // 先选到上限，建立「最近一次合法选择」快照。
    for (let index = 1; index <= 20; index++) {
      await cardByName(wrapper, `知识库${index}`).trigger('click');
    }
    await flushPromises();
    const workbench = wrapper.findComponent({ name: 'RecallWorkbench' });
    expect((workbench.props('targets') as unknown[]).length).toBe(20);

    await cardByName(wrapper, '知识库21').trigger('click');
    await flushPromises();

    // 超限不改写已有选择，也不静默丢弃：回滚到 20 个并明确提示。
    expect((workbench.props('targets') as unknown[]).length).toBe(20);
    expect(messageApi.warning).toHaveBeenCalled();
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
    const wrapper = mountPage();
    await flushPromises();

    const card = cardByName(wrapper, '空索引库');
    expect(card.text()).toContain('暂无就绪文档');
    // 未就绪不等于不可测：仅提示，不禁选。
    expect(card.classes()).not.toContain('cursor-not-allowed');

    await card.trigger('click');
    await flushPromises();
    expect(wrapper.find('.workbench').exists()).toBe(true);
  });

  it('左栏提供手动刷新入口，成功态也可重新拉取库列表', async () => {
    const wrapper = mountPage();
    await flushPromises();
    expect(api.aiKnowledgePreviewTargets).toHaveBeenCalledTimes(1);

    // 刷新为图标按钮，测试替身渲染为 button.a-button-stub。
    const reload = wrapper.find('.a-button-stub');
    if (!reload.exists()) {
      throw new Error('未找到重新加载按钮');
    }
    await reload.trigger('click');
    await flushPromises();
    expect(api.aiKnowledgePreviewTargets).toHaveBeenCalledTimes(2);
  });

  it('列表加载失败时展示错误态与重试入口，而不是业务空态', async () => {
    api.aiKnowledgePreviewTargets.mockRejectedValueOnce(new Error('boom'));
    const wrapper = mountPage();
    await flushPromises();

    expect(wrapper.text()).toContain('可测试知识库列表加载失败');
    expect(wrapper.text()).not.toContain('暂无可测试的知识库');
    expect(wrapper.text()).toContain('重新加载');
  });

  it('缺少 enabled 字段的库按启用处理，可正常选中', async () => {
    api.aiKnowledgePreviewTargets.mockResolvedValueOnce([
      {
        code: 'KB010',
        embeddingModelUnavailable: false,
        id: '10',
        metadataSchemaJson: null,
        name: '兼容库',
        readyCount: 2,
        rerankModelKey: null,
      },
    ]);
    const wrapper = mountPage();
    await flushPromises();

    const card = cardByName(wrapper, '兼容库');
    expect(card.classes()).not.toContain('cursor-not-allowed');
    await card.trigger('click');
    await flushPromises();
    expect(wrapper.find('.workbench').exists()).toBe(true);
  });
});
