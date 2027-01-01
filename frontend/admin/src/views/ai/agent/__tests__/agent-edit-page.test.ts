import { flushPromises, mount } from '@vue/test-utils';
import { h, isRef, reactive } from 'vue';

import { BusinessException } from '@mud/contracts/http';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import AgentEditPage from '../edit/index.vue';

const api = vi.hoisted(() => ({
  aiAgentConfigSchema: vi.fn(),
  aiAgentInfo: vi.fn(),
  aiAgentList: vi.fn(),
  aiAgentPublish: vi.fn(),
  aiAgentPublishCheck: vi.fn(),
  aiAgentSaveDraft: vi.fn(),
  aiAgentTemplateApply: vi.fn(),
  aiAgentUpdate: vi.fn(),
  aiAgentUpdateDraft: vi.fn(),
  aiAgentVersionInfo: vi.fn(),
  aiKnowledgeList: vi.fn(),
  aiMcpServerList: vi.fn(),
  aiModelList: vi.fn(),
  aiPromptList: vi.fn(),
  aiSkillBindInfo: vi.fn(),
  aiSkillList: vi.fn(),
  getAiToolList: vi.fn(),
}));

const state = vi.hoisted(() => ({
  modalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    lock: vi.fn(),
    modalLoading: vi.fn(),
    setData: vi.fn(),
  },
  modalOptions: null as any,
  promptModalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    lock: vi.fn(),
    modalLoading: vi.fn(),
    open: vi.fn(),
    setData: vi.fn(),
  },
  promptModalOptions: null as any,
  previewModalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    lock: vi.fn(),
    modalLoading: vi.fn(),
    open: vi.fn(),
    setData: vi.fn(),
  },
  previewModalOptions: null as any,
  modalCallIndex: 0,
  confirm: vi.fn(),
  validate: vi.fn(),
  warning: vi.fn(),
  success: vi.fn(),
  error: vi.fn(),
}));

vi.mock('@/views/ai/prompt/prompt-modal.vue', () => ({
  default: { name: 'PromptModal' },
}));
vi.mock('@/views/ai/agent/agent-preview-dialog.vue', () => ({
  default: { name: 'AgentPreviewDialog' },
}));

const routeState = vi.hoisted(() => ({
  route: null as any,
  push: vi.fn(),
  replace: vi.fn(),
  setTabTitle: vi.fn(),
  closeCurrentTab: vi.fn(),
}));

vi.mock('vue-router', async (importOriginal) => {
  const actual = await importOriginal<Record<string, unknown>>();
  return {
    ...actual,
    useRoute: () => routeState.route,
    useRouter: () => ({ push: routeState.push, replace: routeState.replace }),
    onBeforeRouteLeave: () => {},
  };
});
vi.mock('@/hooks', () => ({
  useTabs: () => ({
    setTabTitle: routeState.setTabTitle,
    closeCurrentTab: routeState.closeCurrentTab,
  }),
}));

// 路由替换只做记录，不真正切换视图，避免测试挂载编排工作区
routeState.replace.mockResolvedValue(undefined);
routeState.push.mockResolvedValue(undefined);

vi.mock('@/api/ai/agent', () => api);
// 编排页在 graph 模式才请求组件清单；默认 config，这里只需替身避免真实网络
vi.mock('@/api/ai/orchestration', () => ({
  aiAgentTemplateApply: api.aiAgentTemplateApply,
  aiOrchestrationCompile: vi.fn(),
  aiOrchestrationComponents: vi.fn(),
}));

// 字典链路依赖运行时网络；推理档位/思考输出/会话模式选项由后端字典下发，这里按种子文案替身
const dictOptions = vi.hoisted(() => ({
  ai_reasoning_effort: [
    { label: '关闭思考', value: 'none' },
    { label: '低', value: 'low' },
    { label: '中', value: 'medium' },
    { label: '高', value: 'high' },
    { label: '极高', value: 'extra_high' },
  ],
  ai_reasoning_output: [
    { label: '不输出', value: 'none' },
    { label: '摘要', value: 'summary' },
    { label: '完整', value: 'full' },
  ],
  ai_agent_chat_mode: [
    { label: '默认', value: 'default' },
    { label: '先规划后执行', value: 'plan' },
    { label: '仅答疑', value: 'ask' },
  ],
}));
vi.mock('@/utils/dict', () => {
  const find = (
    options: { label: string; value: string }[],
    value?: null | number | string,
  ) =>
    value === undefined || value === null
      ? undefined
      : options.find((item) => String(item.value) === String(value));
  return {
    getDictOptions: (name: string) =>
      (dictOptions as Record<string, { label: string; value: string }[]>)[
        name
      ] ?? [],
    findDictOption: find,
    dictLabel: (
      options: { label: string; value: string }[],
      value?: null | number | string,
    ) => find(options, value)?.label ?? String(value ?? ''),
  };
});
vi.mock('@/api/ai/knowledge', () => ({
  aiKnowledgeList: api.aiKnowledgeList,
}));
vi.mock('@/api/ai/mcp-server', () => ({
  aiMcpServerList: api.aiMcpServerList,
}));
vi.mock('@/api/ai/model', () => ({ aiModelList: api.aiModelList }));
vi.mock('@/api/ai/prompt', () => ({ aiPromptList: api.aiPromptList }));
vi.mock('@/api/ai/skill', () => ({
  aiSkillBindInfo: api.aiSkillBindInfo,
  aiSkillList: api.aiSkillList,
}));
vi.mock('@/api/ai/tool', () => ({ getAiToolList: api.getAiToolList }));
vi.mock('@mud/foundation', async (importOriginal) => {
  // 只补表单栅格：CLIENT_IDS（clientId 来源）等导出必须保留真实实现
  const actual = await importOriginal<Record<string, unknown>>();
  return {
    ...actual,
    FORM_LABEL_COL: {},
    formLabelCol: (width = 100) => ({ style: { width: `${width}px` } }),
  };
});
vi.mock('@/components', () => ({
  Page: {
    name: 'Page',
    props: ['title', 'description', 'autoContentHeight', 'contentClass'],
    setup(_: unknown, { slots }: any) {
      return () => h('div', [slots.extra?.(), slots.default?.()]);
    },
  },
  useVbenModal: (options: any) => {
    // 编辑页依次创建：内联提示词弹窗、草稿试聊抽屉、版本历史弹窗
    state.modalCallIndex += 1;
    const index = state.modalCallIndex;
    if (index === 2) {
      state.previewModalOptions = options;
    }
    return [
      {
        name:
          index === 1
            ? 'PromptModalHost'
            : index === 2
              ? 'PreviewDialogHost'
              : 'AgentVersionModalHost',
        props: ['title', 'width'],
        setup(_: unknown, { slots }: any) {
          return () => slots.default?.();
        },
      },
      index === 1 ? state.promptModalApi : state.previewModalApi,
    ];
  },
}));
vi.mock('@/components/global/form', () => {
  const passthrough = (name: string) => ({
    name,
    setup(_: unknown, { slots }: any) {
      return () => slots.default?.();
    },
  });
  return {
    FormInput: passthrough('FormInput'),
    FormInputNumber: passthrough('FormInputNumber'),
    FormSelect: passthrough('FormSelect'),
    FormTextArea: passthrough('FormTextArea'),
  };
});
// 选择器数据源会读权限上下文，测试里只关心表单把值交给字段
vi.mock('@/components/selectors', () => ({
  createKnowledgeSelectorSource: () => ({ id: 'test-knowledge' }),
  knowledgeSelectorColumns: () => [],
  knowledgeStatusOptions: () => [],
}));
vi.mock('@mud/ui/business/selector', () => ({
  SelectorField: {
    name: 'SelectorField',
    props: ['modelValue', 'mode', 'source'],
    setup(_: unknown, { slots }: any) {
      return () => slots.default?.();
    },
  },
}));
vi.mock('antdv-next', () => {
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => slots.default?.();
    },
  });
  return {
    Form: {
      name: 'AntForm',
      props: ['labelCol', 'model'],
      setup(_: unknown, { expose, slots }: any) {
        expose({ validate: state.validate });
        return () => slots.default?.();
      },
    },
    FormItem: {
      name: 'AntFormItem',
      props: ['extra', 'label', 'name', 'rules', 'tooltip'],
      setup(_: unknown, { slots }: any) {
        return () => slots.default?.();
      },
    },
    Switch: passthrough('AntSwitch'),
    Alert: passthrough('AntAlert', ['class', 'message', 'type']),
    Checkbox: passthrough('AntCheckbox', ['disabled', 'value']),
    CheckboxGroup: passthrough('AntCheckboxGroup', ['class', 'value']),
    Tag: passthrough('AntTag', ['class', 'color']),
    Tooltip: {
      name: 'AntTooltip',
      setup(_: unknown, { slots }: any) {
        return () => [slots.default?.(), slots.title?.()];
      },
    },
    Collapse: passthrough('AntCollapse', ['activeKey', 'ghost', 'size']),
    CollapsePanel: passthrough('AntCollapsePanel', ['header', 'key']),
    Tabs: {
      name: 'AntTabs',
      props: ['activeKey', 'size'],
      setup(_: unknown, { slots }: any) {
        return () => slots.default?.();
      },
    },
    TabPane: passthrough('AntTabPane', ['tab', 'forceRender']),
    Segmented: passthrough('AntSegmented', ['disabled', 'options', 'value']),
    RadioGroup: passthrough('AntRadioGroup', ['options', 'value']),
    Row: passthrough('AntRow', ['gutter']),
    Col: passthrough('AntCol', ['span']),
    // IconPicker（图标字段）依赖：仅挂载不展开面板，透传 default/content 插槽即可
    Input: passthrough('AntInput', [
      'allowClear',
      'placeholder',
      'readonly',
      'size',
      'value',
    ]),
    Popover: {
      name: 'AntPopover',
      props: ['disabled', 'open', 'placement', 'trigger'],
      setup(_: unknown, { slots }: any) {
        return () => [slots.default?.(), slots.content?.()];
      },
    },
    Select: passthrough('AntSelect', [
      'allowClear',
      'disabled',
      'loading',
      'optionFilterProp',
      'options',
      'placeholder',
      'showSearch',
      'size',
      'value',
    ]),
  };
});

const configJson = JSON.stringify({
  mode: 'single',
  modelKey: 'chat-main',
  prompt: { promptKey: 'system.assistant', version: 1 },
  knowledge: {
    ids: ['700'],
    recallEnabled: true,
    strictNoHit: false,
    topK: 3,
    threshold: 0.4,
  },
  skills: { mcpServerIds: ['9001'], toolNames: ['search'] },
  basic: { backgroundImg: '/background.png' },
});

beforeEach(() => {
  vi.clearAllMocks();
  state.promptModalOptions = null;
  state.previewModalOptions = null;
  state.modalCallIndex = 0;
  state.validate.mockReset();
  state.validate.mockResolvedValue(true);
  routeState.route = reactive({
    params: { agentId: 'agent-1' },
    path: '/ai/agent-edit/index/agent-1',
    query: {},
  });
  routeState.push.mockClear();
  routeState.replace.mockClear();
  routeState.setTabTitle.mockClear();
  routeState.closeCurrentTab.mockClear();
  api.aiModelList.mockResolvedValue({ rows: [] });
  api.aiPromptList.mockResolvedValue({ rows: [] });
  api.aiKnowledgeList.mockResolvedValue({ rows: [] });
  api.aiMcpServerList.mockResolvedValue({ rows: [] });
  api.aiSkillList.mockResolvedValue({ rows: [], total: 0 });
  api.aiSkillBindInfo.mockResolvedValue([]);
  api.aiAgentList.mockResolvedValue({ rows: [], total: 0 });
  api.getAiToolList.mockResolvedValue({ items: [] });
  api.aiAgentConfigSchema.mockResolvedValue({ properties: {} });
  api.aiAgentInfo.mockResolvedValue({
    agentKey: 'knowledge-assistant',
    description: '保留说明',
    draftVersionId: 'draft-1',
    icon: 'lucide:bot-message-square',
    name: '知识助手',
    status: '1',
    version: 7,
  });
  api.aiAgentVersionInfo.mockResolvedValue({
    configJson,
    id: 'draft-1',
    knowledgeIds: ['700'],
    mcpServerIds: ['9001'],
    version: 3,
  });
  api.aiAgentUpdateDraft.mockResolvedValue({
    agentId: 'agent-1',
    agentVersionId: 'draft-1',
    assetVersion: 7,
    draftVersion: 4,
    versionNo: 2,
  });
  api.aiAgentUpdate.mockResolvedValue(undefined);
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: {
      error: state.error,
      success: state.success,
      warning: state.warning,
    },
  });
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm: state.confirm, error: vi.fn() },
  });
});

function setRoute(agentId: string, query: Record<string, any> = {}) {
  routeState.route.params.agentId = agentId;
  routeState.route.query = query;
  routeState.route.path = `/ai/agent-edit/index/${agentId}`;
}

async function settle() {
  await flushPromises();
  await flushPromises();
}

/**
 * 拆分后内部状态分散在 draft / options 两个组合式函数中，且以 ref 形式持有。
 * 测试统一经此入口读取：自动解包 ref，保持用例只描述行为、不关心装配位置。
 */
function harness(vm: any): any {
  const refSources = [vm.draft, vm.options];
  return new Proxy(
    {},
    {
      get(_target, prop: string) {
        for (const source of [...refSources, vm]) {
          if (source && prop in source) {
            const value = source[prop];
            return isRef(value) ? value.value : value;
          }
        }
        return undefined;
      },
      set(_target, prop: string, value: unknown) {
        for (const source of refSources) {
          if (source && prop in source) {
            const current = source[prop];
            if (isRef(current)) {
              current.value = value;
              return true;
            }
          }
        }
        return false;
      },
    },
  );
}

// 组件持有 1.5s 自动保存定时器，用例结束必须卸载，否则定时器会漏到后续用例触发提交
const mounted: Array<{ unmount: () => void }> = [];

afterEach(() => {
  for (const wrapper of mounted) {
    wrapper.unmount();
  }
  mounted.length = 0;
});

function mountPage() {
  const wrapper = mount(AgentEditPage, {
    global: {
      stubs: {
        'a-button': { template: '<button><slot /></button>' },
      },
    },
  });
  mounted.push(wrapper);
  return wrapper;
}

describe('智能体草稿编辑', () => {
  it('应用快照时保留父资产字段且未改资产时不写资产行', async () => {
    const wrapper = mountPage();
    await settle();

    expect(harness(wrapper.vm).form).toMatchObject({
      agentKey: 'knowledge-assistant',
      backgroundImg: '/background.png',
      description: '保留说明',
      icon: 'lucide:bot-message-square',
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
      name: '知识助手',
      status: '1',
    });
    await harness(wrapper.vm).autosave.performSave(true);

    expect(api.aiAgentUpdate).not.toHaveBeenCalled();
    expect(api.aiAgentUpdateDraft).toHaveBeenCalledWith({
      agentId: 'agent-1',
      agentVersionId: 'draft-1',
      config: expect.objectContaining({
        basic: expect.objectContaining({ backgroundImg: '/background.png' }),
        knowledge: expect.objectContaining({ ids: ['700'] }),
        skills: expect.objectContaining({ mcpServerIds: ['9001'] }),
      }),
      draftVersion: 3,
      knowledgeIds: ['700'],
    });
  });

  it('知识库绑定不再预取全量列表，已保存引用原样交给选择器', async () => {
    const wrapper = mountPage();
    await settle();

    expect(api.aiKnowledgeList).not.toHaveBeenCalled();
    expect(harness(wrapper.vm).form.knowledgeIds).toEqual(['700']);
  });

  it('以已发布快照为起点时不预填提示词版本，避免无意钉住旧版本', async () => {
    api.aiAgentInfo.mockResolvedValue({
      agentKey: 'knowledge-assistant',
      draftVersionId: null,
      name: '知识助手',
      publishedVersionId: 'ver-published',
      status: '0',
      version: 7,
    });
    api.aiAgentVersionInfo.mockResolvedValue({
      configJson: JSON.stringify({
        ...JSON.parse(configJson),
        prompt: { promptKey: 'system.assistant', version: 9 },
      }),
      id: 'ver-published',
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
      version: 3,
    });
    const wrapper = mountPage();
    await settle();

    expect(api.aiAgentVersionInfo).toHaveBeenCalledWith('ver-published');
    expect(harness(wrapper.vm).form.promptKey).toBe('system.assistant');
    expect(harness(wrapper.vm).form.promptVersion).toBeNull();
  });

  it('读取启用 MCP 服务并按字符串 ID 去重不可用引用', async () => {
    api.aiMcpServerList.mockResolvedValue({
      rows: [
        {
          id: 9001,
          name: 'docs',
          endpoint: 'http://127.0.0.1:5100/mcp',
        },
        {
          id: '9001',
          name: '重复服务',
          endpoint: 'http://127.0.0.1:5101/mcp',
        },
      ],
    });
    api.aiAgentVersionInfo.mockResolvedValue({
      configJson,
      id: 'draft-1',
      knowledgeIds: ['700'],
      mcpServerIds: ['9001', '9002', '9002'],
      version: 3,
    });
    const wrapper = mountPage();
    await settle();

    expect(api.aiMcpServerList).toHaveBeenCalledWith({
      pageSize: 200,
      status: '0',
    });
    expect(harness(wrapper.vm).mcpCards).toEqual([
      {
        subtitle: 'http://127.0.0.1:5100/mcp',
        title: 'docs',
        value: '9001',
      },
      {
        title: 'MCP 服务 #9002（不可用）',
        unavailable: true,
        value: '9002',
      },
    ]);
    expect(harness(wrapper.vm).form.mcpServerIds).toEqual([
      '9001',
      '9002',
      '9002',
    ]);
  });

  it('切换提示词后清除旧版本并在保存报文中使用最新版本', async () => {
    const wrapper = mountPage();
    await settle();
    expect(harness(wrapper.vm).form.promptVersion).toBe(1);
    harness(wrapper.vm).form.promptKey = 'custom.support';
    harness(wrapper.vm).resetPromptVersion();

    await harness(wrapper.vm).autosave.performSave(true);

    expect(api.aiAgentUpdateDraft).toHaveBeenCalledWith(
      expect.objectContaining({
        config: expect.objectContaining({
          prompt: { promptKey: 'custom.support', version: null },
        }),
      }),
    );
  });

  it('清空说明时走独立资产更新并提交空字符串而不是缺省 null', async () => {
    const wrapper = mountPage();
    await settle();
    harness(wrapper.vm).form.description = '   ';

    await harness(wrapper.vm).autosave.performSave(true);

    expect(api.aiAgentUpdate).toHaveBeenCalledWith(
      expect.objectContaining({
        description: '',
        id: 'agent-1',
        version: 7,
      }),
    );
    expect(api.aiAgentUpdateDraft).toHaveBeenCalled();
  });

  it.each([undefined, '{', 'null'])(
    '空或损坏配置 %s 不得清空父资产与关系字段',
    async (json) => {
      api.aiAgentVersionInfo.mockResolvedValue({
        configJson: json,
        id: 'draft-1',
        knowledgeIds: ['701'],
        mcpServerIds: ['9002'],
        version: 3,
      });
      const wrapper = mountPage();
      await settle();

      expect(harness(wrapper.vm).form).toMatchObject({
        agentKey: 'knowledge-assistant',
        description: '保留说明',
        knowledgeIds: ['701'],
        mcpServerIds: ['9002'],
        name: '知识助手',
        status: '1',
      });

      await harness(wrapper.vm).autosave.performSave(true);
      expect(api.aiAgentUpdateDraft).toHaveBeenCalledWith(
        expect.objectContaining({
          config: expect.objectContaining({
            knowledge: expect.objectContaining({ ids: ['701'] }),
            skills: expect.objectContaining({ mcpServerIds: ['9002'] }),
          }),
          knowledgeIds: ['701'],
        }),
      );
    },
  );

  it('配置缺失且未传关系参数时保留当前关联，避免误解绑', () => {
    const wrapper = mountPage();
    harness(wrapper.vm).form.knowledgeIds = ['700'];
    harness(wrapper.vm).form.mcpServerIds = ['9001'];

    harness(wrapper.vm).applyConfig(undefined);

    // 关系 ID 统一保留字符串形式，避免雪花 ID 经 Number() 丢精度
    expect(harness(wrapper.vm).form).toMatchObject({
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
    });
  });

  it('雪花 ID 超过 JS 安全整数时全程保持字符串，保存报文不丢精度', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);
    const knowledgeId = '57440807573000192';

    vm.setKnowledgeIds([knowledgeId]);
    expect(vm.form.knowledgeIds).toEqual([knowledgeId]);

    await vm.autosave.performSave(true);

    expect(api.aiAgentUpdateDraft).toHaveBeenCalledWith(
      expect.objectContaining({
        config: expect.objectContaining({
          knowledge: expect.objectContaining({ ids: [knowledgeId] }),
        }),
        knowledgeIds: [knowledgeId],
      }),
    );
  });

  it('关联资产读取失败时仍保留并打开当前草稿', async () => {
    api.aiModelList.mockRejectedValue(new Error('forbidden'));
    const wrapper = mountPage();

    await settle();

    expect(state.warning).toHaveBeenCalled();
    expect(harness(wrapper.vm).form).toMatchObject({
      agentKey: 'knowledge-assistant',
      modelKey: 'chat-main',
      name: '知识助手',
      status: '1',
    });
  });

  it('新增智能体走草稿创建接口并按逗号串回传适用端', async () => {
    setRoute('new');
    api.aiAgentSaveDraft.mockResolvedValue({
      agentId: 'agent-2',
      agentVersionId: 'draft-2',
      versionNo: 1,
    });
    const wrapper = mountPage();
    await settle();

    Object.assign(harness(wrapper.vm).form, {
      agentKey: 'support-agent',
      icon: 'lucide:bot-message-square',
      name: '客服助手',
      modelKey: 'chat-main',
      promptKey: 'system.assistant',
      visibleDomains: ['biz', 'app'],
    });
    await harness(wrapper.vm).autosave.performSave(true);

    expect(api.aiAgentSaveDraft).toHaveBeenCalledWith(
      expect.objectContaining({
        agentKey: 'support-agent',
        icon: 'lucide:bot-message-square',
        name: '客服助手',
        visibleDomains: 'biz,app',
        config: expect.objectContaining({ mode: 'single' }),
      }),
    );
    expect(api.aiAgentUpdateDraft).not.toHaveBeenCalled();
  });

  it('清空图标时提交空串以清除，而不是省略字段', async () => {
    setRoute('new');
    api.aiAgentSaveDraft.mockResolvedValue({
      agentId: 'agent-3',
      agentVersionId: 'draft-3',
      versionNo: 1,
    });
    const wrapper = mountPage();
    await settle();

    Object.assign(harness(wrapper.vm).form, {
      agentKey: 'no-icon-agent',
      icon: '',
      name: '无图标助手',
      modelKey: 'chat-main',
      promptKey: 'system.assistant',
    });
    await harness(wrapper.vm).autosave.performSave(true);

    expect(api.aiAgentSaveDraft).toHaveBeenCalledWith(
      expect.objectContaining({
        icon: '',
      }),
    );
  });

  it('默认表单经 buildConfig/applyConfig 往返后字段不漂移', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);
    const expected = JSON.parse(JSON.stringify(vm.form));

    const config = vm.buildConfig();
    vm.applyConfig(
      JSON.stringify(config),
      expected.knowledgeIds,
      expected.mcpServerIds,
    );

    expect(vm.form).toEqual(expected);
  });

  it('对话模型只列出 Chat 类型，已保存但不可用的模型保留占位', async () => {
    api.aiModelList.mockResolvedValue({
      rows: [
        { displayName: '主模型', modelKey: 'chat-main' },
        { displayName: '向量模型', modelKey: 'embed', modelType: 'Embedding' },
        { displayName: '重排模型', modelKey: 'rerank', modelType: 'Rerank' },
      ],
    });
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);

    expect(vm.modelOptions).toEqual([
      { label: '主模型（chat-main）', value: 'chat-main' },
    ]);

    vm.form.modelKey = 'retired-model';
    expect(vm.modelOptions[vm.modelOptions.length - 1]).toEqual({
      label: '模型 retired-model（不可用）',
      value: 'retired-model',
    });
  });

  it('提示词缺失时保留不可用占位而不是只显示裸 key', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);

    expect(vm.promptOptions).toEqual([
      { label: '提示词 system.assistant（不可用）', value: 'system.assistant' },
    ]);
  });

  it('内联新建提示词后刷新下拉并选中新提示词，平台槽位仍然不出现', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);

    api.aiPromptList.mockResolvedValueOnce({
      rows: [
        { isSlot: false, name: '客服提示词', promptKey: 'chat.service' },
        { isSlot: true, name: '检索查询改写', promptKey: 'rag.query.condense' },
      ],
    });
    vm.createPrompt();
    expect(state.promptModalApi.open).toHaveBeenCalledTimes(1);

    await vm.promptCreated('chat.service');

    expect(api.aiPromptList).toHaveBeenCalledWith(
      expect.objectContaining({ isSlot: false }),
    );
    expect(vm.promptOptions).toEqual([
      { label: '客服提示词（chat.service）', value: 'chat.service' },
    ]);
    expect(vm.form.promptKey).toBe('chat.service');
    expect(vm.form.promptVersion).toBeNull();
  });

  it('校验失败时切到出错字段所在页并阻止提交', async () => {
    const wrapper = mountPage();
    await settle();
    state.validate.mockRejectedValueOnce({
      errorFields: [{ name: ['modelKey'] }, { name: ['promptKey'] }],
    });

    await harness(wrapper.vm).autosave.performSave(true);

    expect(harness(wrapper.vm).activeTab).toBe('runtime');
    expect(harness(wrapper.vm).validationError).toContain('2');
    expect(api.aiAgentUpdateDraft).not.toHaveBeenCalled();
  });

  it('新增保存走草稿创建接口并同步跳转到正式编辑地址，不再关窗返回列表', async () => {
    setRoute('new');
    api.aiAgentSaveDraft.mockResolvedValue({
      agentId: 'agent-2',
      agentVersionId: 'draft-2',
      assetVersion: 1,
      draftVersion: 1,
      versionNo: 1,
    });
    const wrapper = mountPage();
    await settle();
    Object.assign(harness(wrapper.vm).form, {
      agentKey: 'support-agent',
      name: '客服助手',
      modelKey: 'chat-main',
      promptKey: 'system.assistant',
    });

    await harness(wrapper.vm).autosave.performSave(true);

    expect(api.aiAgentSaveDraft).toHaveBeenCalled();
    expect(routeState.replace).toHaveBeenCalledWith(
      expect.objectContaining({ path: '/ai/agent-edit/index/agent-2' }),
    );
    expect(state.confirm).not.toHaveBeenCalled();
    expect(routeState.push).not.toHaveBeenCalledWith('/ai/agent');
  });

  it('详情加载失败时复位表单并保留错误态，重试后恢复加载', async () => {
    const wrapper = mountPage();
    await settle();
    expect(harness(wrapper.vm).form.agentKey).toBe('knowledge-assistant');

    api.aiAgentInfo.mockRejectedValueOnce(new Error('boom'));
    setRoute('agent-2');
    await settle();

    expect(harness(wrapper.vm).form.agentKey).toBe('');
    expect(harness(wrapper.vm).isUpdate).toBe(false);
    expect(harness(wrapper.vm).loadFailed).toBe(true);
    expect(routeState.push).not.toHaveBeenCalledWith('/ai/agent');

    await (wrapper.vm as any).handleRetryLoad();
    await settle();
    expect(harness(wrapper.vm).form.agentKey).toBe('knowledge-assistant');
    expect(harness(wrapper.vm).loadFailed).toBe(false);
  });

  it('关闭知识召回时联动清除严格无命中', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);
    vm.form.strictNoHit = true;

    vm.handleRecallChange(false);

    expect(vm.form.strictNoHit).toBe(false);
  });

  it('分层编排下引用深度随往返保持，越界值被前端规则拦截', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);

    // 默认 8；buildConfig 原样提交，applyConfig 从快照回填
    expect(vm.form.maxReferenceDepth).toBe(8);
    const config = vm.buildConfig();
    expect(config.orchestration.maxReferenceDepth).toBe(8);

    vm.form.maxReferenceDepth = 4;
    expect(vm.buildConfig().orchestration.maxReferenceDepth).toBe(4);

    // 1–8 之外即时报错，不依赖后端弹错
    await expect(
      vm.numericRules.maxReferenceDepth[0].validator({}, 9),
    ).rejects.toThrow();
    await expect(
      vm.numericRules.maxReferenceDepth[0].validator({}, 1),
    ).resolves.toBeUndefined();
  });

  it('分层编排未选子智能体时校验失败，选中后通过', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);
    vm.form.mode = 'hierarchical';
    vm.form.subAgentIds = [];

    const requiredRule = vm.formRules.subAgentIds[0];
    await expect(requiredRule.validator({}, [])).rejects.toThrow();

    await expect(requiredRule.validator({}, [700])).resolves.toBeUndefined();
    vm.form.mode = 'single';
    await expect(requiredRule.validator({}, [])).resolves.toBeUndefined();
  });

  it('一键移除失效引用，保留仍然可用的绑定与可升级旧版本', async () => {
    api.aiMcpServerList.mockResolvedValue({
      rows: [{ id: 9001, name: 'docs', endpoint: 'http://127.0.0.1/mcp' }],
    });
    api.aiSkillList.mockResolvedValue({
      rows: [
        {
          description: '',
          id: '10',
          latestVersionId: '102',
          latestVersionNo: 2,
          name: 'data-report',
          status: '0',
        },
      ],
      total: 1,
    });
    api.aiSkillBindInfo.mockResolvedValue([
      {
        deleted: false,
        description: '',
        latestVersionId: '102',
        latestVersionNo: 2,
        skillId: '10',
        skillName: 'data-report',
        skillStatus: '0',
        versionId: '101',
        versionNo: 1,
      },
      {
        deleted: false,
        description: '',
        latestVersionId: '103',
        latestVersionNo: 1,
        skillId: '30',
        skillName: 'disabled-skill',
        skillStatus: '1',
        versionId: '103',
        versionNo: 1,
      },
      {
        deleted: true,
        description: '',
        latestVersionId: null,
        latestVersionNo: null,
        skillId: '40',
        skillName: 'gone-skill',
        skillStatus: '0',
        versionId: '104',
        versionNo: 1,
      },
      {
        deleted: true,
        description: '',
        latestVersionId: null,
        latestVersionNo: null,
        skillId: '0',
        skillName: '',
        skillStatus: '',
        versionId: '105',
        versionNo: 0,
      },
    ]);
    api.aiAgentList.mockResolvedValue({
      rows: [
        {
          agentKey: 'sub-agent',
          id: 66,
          isBuiltIn: false,
          name: '子助手',
          publishedVersionId: 'ver-1',
        },
      ],
      total: 1,
    });
    api.aiAgentVersionInfo.mockResolvedValue({
      configJson,
      id: 'draft-1',
      knowledgeIds: ['700'],
      mcpServerIds: ['9001', '9002'],
      skillVersionIds: ['101', '103', '104', '105'],
      subAgentIds: ['66', '67'],
      version: 3,
    });
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);

    expect(vm.invalidMcpIds).toEqual(['9002']);
    // 已停用 / 已删除 / 不存在的版本算失效；可升级的旧版本 101 不算
    expect(vm.invalidSkillVersionIds).toEqual(['103', '104', '105']);
    expect(vm.invalidSubAgentIds).toEqual(['67']);
    expect(vm.invalidReferenceCount).toBe(5);

    vm.clearInvalidReferences();

    expect(vm.form.mcpServerIds).toEqual(['9001']);
    expect(vm.form.skillVersionIds).toEqual(['101']);
    expect(vm.form.subAgentIds).toEqual(['66']);
    expect(vm.invalidReferenceCount).toBe(0);
  });

  it('已绑定旧版本展示升级标记并可一键替换为最新版本', async () => {
    api.aiSkillList.mockResolvedValue({
      rows: [
        {
          description: '报表技能',
          id: '10',
          latestVersionId: '102',
          latestVersionNo: 2,
          name: 'data-report',
          status: '0',
        },
      ],
      total: 1,
    });
    api.aiSkillBindInfo.mockResolvedValue([
      {
        deleted: false,
        description: '旧版',
        latestVersionId: '102',
        latestVersionNo: 2,
        skillId: '10',
        skillName: 'data-report',
        skillStatus: '0',
        versionId: '101',
        versionNo: 1,
      },
    ]);
    api.aiAgentVersionInfo.mockResolvedValue({
      configJson,
      id: 'draft-1',
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
      skillVersionIds: ['101'],
      version: 3,
    });
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);

    expect(api.aiSkillList).toHaveBeenCalledWith({
      pageSize: 200,
      status: '0',
    });
    expect(api.aiSkillBindInfo).toHaveBeenCalledWith(['101']);
    const oldCard = vm.skillCards.find((card: any) => card.value === '101');
    expect(oldCard).toMatchObject({
      outdated: true,
      latestVersionId: '102',
      latestVersionNo: 2,
      subtitle: 'v1',
      title: 'data-report',
    });
    expect(vm.skillCards.some((card: any) => card.value === '102')).toBe(true);

    vm.upgradeSkill(oldCard);

    expect(vm.form.skillVersionIds).toEqual(['102']);
    expect(vm.buildConfig().skills.skillVersionIds).toEqual(['102']);
  });

  it('已停用与已删除的绑定分别标记且不受升级影响', async () => {
    api.aiSkillList.mockResolvedValue({
      rows: [
        {
          description: '',
          id: '10',
          latestVersionId: '102',
          latestVersionNo: 2,
          name: 'data-report',
          status: '0',
        },
      ],
      total: 1,
    });
    api.aiSkillBindInfo.mockResolvedValue([
      {
        deleted: false,
        description: '',
        latestVersionId: '202',
        latestVersionNo: 2,
        skillId: '20',
        skillName: 'disabled-skill',
        skillStatus: '1',
        versionId: '201',
        versionNo: 1,
      },
      {
        deleted: true,
        description: '',
        latestVersionId: null,
        latestVersionNo: null,
        skillId: '30',
        skillName: 'gone-skill',
        skillStatus: '0',
        versionId: '301',
        versionNo: 1,
      },
    ]);
    api.aiAgentVersionInfo.mockResolvedValue({
      configJson,
      id: 'draft-1',
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
      skillVersionIds: ['201', '301'],
      version: 3,
    });
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);

    const disabled = vm.skillCards.find((card: any) => card.value === '201');
    const deleted = vm.skillCards.find((card: any) => card.value === '301');
    expect(disabled).toMatchObject({
      disabled: true,
      outdated: false,
      title: 'disabled-skill',
    });
    expect(deleted).toMatchObject({
      deleted: true,
      outdated: false,
      unavailable: true,
      title: 'gone-skill',
    });
  });

  it('同一技能只允许绑定一个版本，勾选最新版本会替换旧版本', async () => {
    api.aiSkillList.mockResolvedValue({
      rows: [
        {
          description: '',
          id: '10',
          latestVersionId: '102',
          latestVersionNo: 2,
          name: 'data-report',
          status: '0',
        },
      ],
      total: 1,
    });
    api.aiSkillBindInfo.mockResolvedValue([
      {
        deleted: false,
        description: '',
        latestVersionId: '102',
        latestVersionNo: 2,
        skillId: '10',
        skillName: 'data-report',
        skillStatus: '0',
        versionId: '101',
        versionNo: 1,
      },
    ]);
    api.aiAgentVersionInfo.mockResolvedValue({
      configJson,
      id: 'draft-1',
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
      skillVersionIds: ['101'],
      version: 3,
    });
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);

    vm.skillKeys = ['101', '102'];

    expect(vm.form.skillVersionIds).toEqual(['102']);
  });

  it('未授权技能在选项上标注「未授权」，已授权技能不标注', async () => {
    api.aiSkillList.mockResolvedValue({
      rows: [
        {
          description: '',
          id: '55',
          latestVersionId: '551',
          latestVersionNo: 2,
          name: 'package-a',
          status: '0',
        },
        {
          description: '',
          id: '57',
          latestVersionId: '571',
          latestVersionNo: 1,
          name: 'package-b',
          status: '0',
        },
      ],
      total: 2,
    });
    // 仅 package-a 已授权给某角色，package-b 无角色授权（普通用户运行期看不到）
    api.getAiToolList.mockResolvedValue({
      items: [
        {
          name: 'package-a',
          displayName: 'package-a',
          description: '',
          categoryCode: 'skill',
          toolKey: 'skill:package-a',
          requiresGrant: true,
          roleGrants: [{ roleId: '5', roleName: '管理员', state: 'enabled' }],
        },
        {
          name: 'package-b',
          displayName: 'package-b',
          description: '',
          categoryCode: 'skill',
          toolKey: 'skill:package-b',
          requiresGrant: true,
          roleGrants: [],
        },
      ],
    });

    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);
    const cards = vm.skillCards as {
      notGranted?: boolean;
      value: string;
    }[];

    expect(cards.find((item) => item.value === '551')?.notGranted).toBe(false);
    expect(cards.find((item) => item.value === '571')?.notGranted).toBe(true);
  });

  it('业务工具卡片按来源过滤，展示中文名、授权状态与失效占位', async () => {
    api.getAiToolList.mockResolvedValue({
      items: [
        {
          name: 'get_current_user',
          displayName: '当前用户信息',
          description: '获取当前登录用户',
          categoryCode: 'builtin',
          requiresGrant: false,
          roleGrants: [],
          toolKey: 'builtin:get_current_user',
        },
        {
          name: 'search_docs',
          displayName: '文档检索',
          description: '检索文档',
          categoryCode: 'business',
          requiresGrant: true,
          roleGrants: [{ roleId: '5', roleName: '管理员', state: 'enabled' }],
          toolKey: 'business:search_docs',
        },
        {
          name: 'denied_tool',
          displayName: '',
          description: '',
          categoryCode: 'business',
          requiresGrant: true,
          roleGrants: [],
          toolKey: 'business:denied_tool',
        },
        {
          name: 'skill_demo',
          displayName: '技能',
          description: '',
          categoryCode: 'skill',
          requiresGrant: true,
          roleGrants: [],
          toolKey: 'skill:demo',
        },
        {
          name: 'agent_1',
          displayName: '子智能体',
          description: '',
          categoryCode: 'agent',
          requiresGrant: true,
          roleGrants: [],
          toolKey: 'agent:1',
        },
        {
          name: 'mcp_tool',
          displayName: 'MCP 工具',
          description: '',
          categoryCode: 'mcp',
          requiresGrant: true,
          roleGrants: [],
          toolKey: 'mcp:1:x',
        },
      ],
    });
    api.aiAgentVersionInfo.mockResolvedValue({
      configJson: JSON.stringify({
        ...JSON.parse(configJson),
        skills: { toolNames: ['search_docs', 'removed_tool'] },
      }),
      id: 'draft-1',
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
      version: 3,
    });
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);

    expect(vm.toolCards).toEqual([
      {
        value: 'get_current_user',
        title: '当前用户信息',
        subtitle: 'get_current_user',
        description: '获取当前登录用户',
        notGranted: false,
      },
      {
        value: 'search_docs',
        title: '文档检索',
        subtitle: 'search_docs',
        description: '检索文档',
        notGranted: false,
      },
      {
        value: 'denied_tool',
        title: 'denied_tool',
        subtitle: '',
        description: '',
        notGranted: true,
      },
      {
        value: 'removed_tool',
        title: '工具 removed_tool（不可用）',
        unavailable: true,
      },
    ]);
    expect(vm.skillTabLabels.tools).toBe('业务工具 (2)');

    vm.toolKeyword = '文档';
    expect(vm.filteredToolCards.map((card: any) => card.value)).toEqual([
      'search_docs',
    ]);
    vm.toolKeyword = '';
    expect(vm.filteredToolCards).toHaveLength(4);
  });

  it('校验失败时同步切换到技能子页，避免报错藏在未激活页', async () => {
    const wrapper = mountPage();
    await settle();
    state.validate.mockRejectedValueOnce({
      errorFields: [{ name: ['mcpServerIds'] }],
    });

    await harness(wrapper.vm).autosave.performSave(true);

    expect(harness(wrapper.vm).activeTab).toBe('skills');
    expect(harness(wrapper.vm).skillSubTab).toBe('mcp');
    expect(api.aiAgentUpdateDraft).not.toHaveBeenCalled();
  });

  it('从模板创建走套用端点：预填草稿并切到编排页，不触发提示词弹窗', async () => {
    setRoute('new', { templateKey: 'knowledge-qa' });
    api.aiAgentTemplateApply.mockResolvedValue({
      agentKey: 'knowledge-qa-250101120000',
      configJson: JSON.stringify({
        ...JSON.parse(configJson),
        orchestrationMode: 'graph',
        workflow: {
          edges: [],
          nodes: [{ name: '大模型', nodeId: 'llm_1', type: 'Llm' }],
          schemaVersion: 1,
        },
      }),
      description: '模板说明',
      knowledgeIds: ['700'],
      name: '知识问答',
    });
    const wrapper = mountPage();

    await settle();

    expect(api.aiAgentTemplateApply).toHaveBeenCalledTimes(1);
    expect(state.promptModalApi.open).not.toHaveBeenCalled();
    expect(harness(wrapper.vm).form).toMatchObject({
      agentKey: 'knowledge-qa-250101120000',
      description: '模板说明',
      name: '知识问答',
      orchestrationMode: 'graph',
    });
    expect(harness(wrapper.vm).form.workflow?.nodes).toHaveLength(1);
    // 模板预填是起点而非用户编辑：保持已保存态，避免自动保存立即落库创建草稿
    expect(harness(wrapper.vm).dirty).toBe(false);
    await (wrapper.vm as any).autosave.flushAutosave();
    expect(api.aiAgentSaveDraft).not.toHaveBeenCalled();
    expect(routeState.replace).toHaveBeenCalledWith(
      expect.objectContaining({
        query: expect.not.objectContaining({ templateKey: expect.anything() }),
      }),
    );
    expect(routeState.replace).toHaveBeenCalledWith(
      expect.objectContaining({
        query: expect.objectContaining({ view: 'graph' }),
      }),
    );
    expect(state.success).toHaveBeenCalled();
  });

  it('离开编辑页跳转到其他路由时，不重置缓存实例的表单', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);
    vm.form.name = '本地未保存修改';

    routeState.route.params.agentId = undefined;
    routeState.route.path = '/ai/agent';
    routeState.route.query = {};
    await settle();

    expect(api.aiAgentInfo).toHaveBeenCalledTimes(1);
    expect(vm.form.name).toBe('本地未保存修改');
  });

  it('缓存的新建标签再次进入同一模板时重新套用且不自动落库', async () => {
    setRoute('new', { templateKey: 'knowledge-qa' });
    api.aiAgentTemplateApply.mockResolvedValue({
      agentKey: 'knowledge-qa-250101120000',
      configJson: JSON.stringify({ modelKey: 'chat-main' }),
      description: '模板说明',
      name: '知识问答',
    });
    const wrapper = mountPage();
    await settle();

    // 模拟当前实例已创建草稿并切到正式主键，随后标签再次被复用进入同一模板
    routeState.route.params.agentId = 'agent-9';
    routeState.route.path = '/ai/agent-edit/index/agent-9';
    routeState.route.query = {};
    await settle();
    setRoute('new', { templateKey: 'knowledge-qa' });
    await settle();

    expect(api.aiAgentTemplateApply).toHaveBeenCalledTimes(2);
    expect(harness(wrapper.vm).form.agentKey).toBe('knowledge-qa-250101120000');
    expect(harness(wrapper.vm).dirty).toBe(false);
    await (wrapper.vm as any).autosave.flushAutosave();
    expect(api.aiAgentSaveDraft).not.toHaveBeenCalled();
  });

  it('套用端点失败时保留空白表单并提示，不清空已加载草稿', async () => {
    setRoute('new', { templateKey: 'broken-template' });
    api.aiAgentTemplateApply.mockRejectedValue(new Error('boom'));
    const wrapper = mountPage();

    await settle();

    expect(harness(wrapper.vm).form.orchestrationMode).toBe('config');
    expect(state.error).toHaveBeenCalled();
  });

  it('保存响应原子回写草稿版本，连续保存不额外补拉锁版本', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);
    const versionCalls = api.aiAgentVersionInfo.mock.calls.length;

    await vm.autosave.performSave(true);
    expect(api.aiAgentUpdateDraft).toHaveBeenNthCalledWith(
      1,
      expect.objectContaining({ draftVersion: 3 }),
    );
    expect(api.aiAgentVersionInfo.mock.calls.length).toBe(versionCalls);

    api.aiAgentUpdateDraft.mockResolvedValueOnce({
      agentId: 'agent-1',
      agentVersionId: 'draft-1',
      assetVersion: 7,
      draftVersion: 5,
      versionNo: 2,
    });
    await vm.autosave.performSave(true);
    expect(api.aiAgentUpdateDraft).toHaveBeenNthCalledWith(
      2,
      expect.objectContaining({ draftVersion: 4 }),
    );
    expect(api.aiAgentVersionInfo.mock.calls.length).toBe(versionCalls);
  });

  it('601 冲突后刷新草稿版本并允许手动重试成功', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);
    api.aiAgentVersionInfo.mockResolvedValue({
      configJson,
      id: 'draft-1',
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
      version: 5,
    });
    api.aiAgentUpdateDraft.mockRejectedValueOnce(
      new BusinessException(601, '数据已被修改'),
    );

    const conflict = await vm.autosave.performSave(true);

    expect(conflict).toMatchObject({ conflict: true, ok: false });
    expect(vm.validationError).toContain('已被他人修改');
    api.aiAgentUpdateDraft.mockResolvedValueOnce({
      agentId: 'agent-1',
      agentVersionId: 'draft-1',
      assetVersion: 7,
      draftVersion: 6,
      versionNo: 2,
    });
    const retried = await vm.autosave.performSave(true);
    expect(retried).toMatchObject({ conflict: false, ok: true });
    expect(api.aiAgentUpdateDraft).toHaveBeenLastCalledWith(
      expect.objectContaining({ draftVersion: 5 }),
    );
    expect(vm.dirty).toBe(false);
  });

  it('保存请求在途期间修改表单不被并入基线，仍保持未保存', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);
    let resolveSave!: (value: unknown) => void;
    api.aiAgentUpdateDraft.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveSave = resolve;
        }),
    );
    vm.form.temperature = 0.3;
    const saving = vm.autosave.performSave(true);
    await settle();
    vm.form.temperature = 0.7;

    resolveSave({
      agentId: 'agent-1',
      agentVersionId: 'draft-1',
      assetVersion: 7,
      draftVersion: 4,
      versionNo: 2,
    });
    const outcome = await saving;

    expect(outcome.ok).toBe(true);
    expect(vm.dirty).toBe(true);
    expect((vm.autosave.saveState as { value: string }).value).toBe('unsaved');
  });

  it('发布成功后重建会话，不刷新页面可继续保存', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);
    const sessionBefore = vm.sessionKey;
    const infoCallsBefore = api.aiAgentInfo.mock.calls.length;
    api.aiAgentInfo.mockResolvedValue({
      agentKey: 'knowledge-assistant',
      draftVersionId: 'draft-1',
      id: 77,
      name: '知识助手',
      status: '1',
      version: 7,
    });
    api.aiAgentPublishCheck.mockResolvedValue({ issues: [] });
    api.aiAgentPublish.mockResolvedValue(undefined);
    let confirmOptions: undefined | { onOk?: () => Promise<void> };
    state.confirm.mockImplementationOnce((options: typeof confirmOptions) => {
      confirmOptions = options;
    });

    await (wrapper.vm as any).handlePublish();
    expect(api.aiAgentPublishCheck).toHaveBeenCalledWith(77, 'draft-1');
    expect(confirmOptions?.onOk).toBeTypeOf('function');
    await confirmOptions?.onOk?.();
    await settle();

    expect(api.aiAgentPublish).toHaveBeenCalledWith(77, {
      agentVersionId: 'draft-1',
      version: 3,
    });
    expect(vm.sessionKey).toBe(sessionBefore + 1);
    expect(api.aiAgentInfo.mock.calls.length).toBeGreaterThanOrEqual(
      infoCallsBefore + 2,
    );
  });

  it('版本历史操作后触发会话重载并刷新草稿锁版本', async () => {
    const wrapper = mountPage();
    await settle();
    const vm = harness(wrapper.vm);
    const sessionBefore = vm.sessionKey;
    const versionCalls = api.aiAgentVersionInfo.mock.calls.length;

    await (wrapper.vm as any).handleVersionReload();
    await settle();

    expect(vm.sessionKey).toBe(sessionBefore + 1);
    expect(api.aiAgentVersionInfo.mock.calls.length).toBeGreaterThan(
      versionCalls,
    );
  });

  it('编排图模式下运行配置分节仍可编辑，不再锁定接管', async () => {
    setRoute('agent-1', { step: '1', view: 'config' });
    api.aiAgentVersionInfo.mockResolvedValue({
      configJson: JSON.stringify({
        ...JSON.parse(configJson),
        orchestrationMode: 'graph',
        workflow: {
          edges: [],
          nodes: [{ name: '模型', nodeId: 'llm_1', params: {}, type: 'Llm' }],
          schemaVersion: 1,
        },
      }),
      id: 'draft-1',
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
      version: 3,
    });
    const wrapper = mountPage();
    await settle();

    expect(harness(wrapper.vm).form.orchestrationMode).toBe('graph');
    expect(harness(wrapper.vm).activeSection).toBe('runtime');
    expect(wrapper.html()).not.toContain('pointer-events-none opacity-60');
  });
});
