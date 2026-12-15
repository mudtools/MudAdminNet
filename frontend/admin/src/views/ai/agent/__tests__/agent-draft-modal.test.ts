import { mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import AgentDraftModal from '../agent-draft-modal.vue';

const api = vi.hoisted(() => ({
  aiAgentConfigSchema: vi.fn(),
  aiAgentInfo: vi.fn(),
  aiAgentList: vi.fn(),
  aiAgentSaveDraft: vi.fn(),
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
}));

vi.mock('@/views/ai/prompt/prompt-modal.vue', () => ({
  default: { name: 'PromptModal' },
}));
vi.mock('@/views/ai/agent/agent-preview-dialog.vue', () => ({
  default: { name: 'AgentPreviewDialog' },
}));

vi.mock('@/api/ai/agent', () => api);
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
  useVbenModal: (options: any) => {
    // 组件内有三次调用：智能体弹窗本体、内联提示词弹窗、草稿试聊抽屉，按顺序区分
    state.modalCallIndex += 1;
    const index = state.modalCallIndex;
    if (index === 1) {
      state.modalOptions = options;
    } else if (index === 2) {
      state.promptModalOptions = options;
    } else {
      state.previewModalOptions = options;
    }
    return [
      {
        name:
          index === 1
            ? 'BasicModal'
            : index === 2
              ? 'PromptModalHost'
              : 'PreviewDialogHost',
        props: ['title', 'width'],
        setup(_: unknown, { slots }: any) {
          return () => slots.default?.();
        },
      },
      index === 1
        ? state.modalApi
        : index === 2
          ? state.promptModalApi
          : state.previewModalApi,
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
    Segmented: passthrough('AntSegmented', ['options', 'value']),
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
  state.modalOptions = null;
  state.promptModalOptions = null;
  state.previewModalOptions = null;
  state.modalCallIndex = 0;
  state.validate.mockReset();
  state.validate.mockResolvedValue(true);
  state.modalApi.getData.mockReturnValue({ agentId: 'agent-1' });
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
    versionNo: 2,
  });
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: { warning: state.warning },
  });
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm: state.confirm, error: vi.fn() },
  });
});

function mountModal() {
  return mount(AgentDraftModal, {
    global: {
      stubs: {
        'a-button': { template: '<button><slot /></button>' },
      },
    },
  });
}

describe('智能体草稿编辑', () => {
  it('应用快照时保留父资产字段并在保存报文中回传', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    expect((wrapper.vm as any).formData).toMatchObject({
      agentKey: 'knowledge-assistant',
      backgroundImg: '/background.png',
      description: '保留说明',
      icon: 'lucide:bot-message-square',
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
      name: '知识助手',
      status: '1',
    });
    await (wrapper.vm as any).handleConfirm();

    expect(api.aiAgentUpdateDraft).toHaveBeenCalledWith(
      expect.objectContaining({
        agentId: 'agent-1',
        agentKey: 'knowledge-assistant',
        config: expect.objectContaining({
          basic: expect.objectContaining({ backgroundImg: '/background.png' }),
          knowledge: expect.objectContaining({ ids: ['700'] }),
          skills: expect.objectContaining({ mcpServerIds: ['9001'] }),
        }),
        description: '保留说明',
        icon: 'lucide:bot-message-square',
        name: '知识助手',
        status: '1',
        version: 7,
      }),
    );
  });

  it('知识库绑定不再预取全量列表，已保存引用原样交给选择器', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    expect(api.aiKnowledgeList).not.toHaveBeenCalled();
    expect((wrapper.vm as any).formData.knowledgeIds).toEqual(['700']);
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
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    expect(api.aiAgentVersionInfo).toHaveBeenCalledWith('ver-published');
    expect((wrapper.vm as any).formData.promptKey).toBe('system.assistant');
    expect((wrapper.vm as any).formData.promptVersion).toBeNull();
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
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    expect(api.aiMcpServerList).toHaveBeenCalledWith({
      pageSize: 200,
      status: '0',
    });
    expect((wrapper.vm as any).mcpCards).toEqual([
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
    expect((wrapper.vm as any).formData.mcpServerIds).toEqual([
      '9001',
      '9002',
      '9002',
    ]);
  });

  it('切换提示词后清除旧版本并在保存报文中使用最新版本', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    expect((wrapper.vm as any).formData.promptVersion).toBe(1);
    (wrapper.vm as any).formData.promptKey = 'custom.support';
    (wrapper.vm as any).resetPromptVersion();

    await (wrapper.vm as any).handleConfirm();

    expect(api.aiAgentUpdateDraft).toHaveBeenCalledWith(
      expect.objectContaining({
        config: expect.objectContaining({
          prompt: { promptKey: 'custom.support', version: null },
        }),
      }),
    );
  });

  it('清空说明时提交空字符串而不是缺省 null', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    (wrapper.vm as any).formData.description = '   ';

    await (wrapper.vm as any).handleConfirm();

    expect(api.aiAgentUpdateDraft).toHaveBeenCalledWith(
      expect.objectContaining({ description: '' }),
    );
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
      const wrapper = mountModal();
      await state.modalOptions.onOpenChange(true);

      expect((wrapper.vm as any).formData).toMatchObject({
        agentKey: 'knowledge-assistant',
        description: '保留说明',
        knowledgeIds: ['701'],
        mcpServerIds: ['9002'],
        name: '知识助手',
        status: '1',
      });

      await (wrapper.vm as any).handleConfirm();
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
    const wrapper = mountModal();
    (wrapper.vm as any).formData.knowledgeIds = ['700'];
    (wrapper.vm as any).formData.mcpServerIds = ['9001'];

    (wrapper.vm as any).applyConfig(undefined);

    // 关系 ID 统一保留字符串形式，避免雪花 ID 经 Number() 丢精度
    expect((wrapper.vm as any).formData).toMatchObject({
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
    });
  });

  it('雪花 ID 超过 JS 安全整数时全程保持字符串，保存报文不丢精度', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;
    const knowledgeId = '57440807573000192';

    vm.setKnowledgeIds([knowledgeId]);
    expect(vm.formData.knowledgeIds).toEqual([knowledgeId]);

    await vm.handleConfirm();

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
    const wrapper = mountModal();

    await expect(state.modalOptions.onOpenChange(true)).resolves.toBeNull();

    expect(state.warning).toHaveBeenCalled();
    expect((wrapper.vm as any).formData).toMatchObject({
      agentKey: 'knowledge-assistant',
      modelKey: 'chat-main',
      name: '知识助手',
      status: '1',
    });
  });

  it('新增智能体走草稿创建接口并按逗号串回传适用端', async () => {
    state.modalApi.getData.mockReturnValue({});
    api.aiAgentSaveDraft.mockResolvedValue({
      agentId: 'agent-2',
      agentVersionId: 'draft-2',
      versionNo: 1,
    });
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    Object.assign((wrapper.vm as any).formData, {
      agentKey: 'support-agent',
      icon: 'lucide:bot-message-square',
      name: '客服助手',
      modelKey: 'chat-main',
      promptKey: 'system.assistant',
      visibleDomains: ['biz', 'app'],
    });
    await (wrapper.vm as any).handleConfirm();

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
    state.modalApi.getData.mockReturnValue({});
    api.aiAgentSaveDraft.mockResolvedValue({
      agentId: 'agent-3',
      agentVersionId: 'draft-3',
      versionNo: 1,
    });
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    Object.assign((wrapper.vm as any).formData, {
      agentKey: 'no-icon-agent',
      icon: '',
      name: '无图标助手',
      modelKey: 'chat-main',
      promptKey: 'system.assistant',
    });
    await (wrapper.vm as any).handleConfirm();

    expect(api.aiAgentSaveDraft).toHaveBeenCalledWith(
      expect.objectContaining({
        icon: '',
      }),
    );
  });

  it('默认表单经 buildConfig/applyConfig 往返后字段不漂移', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;
    const expected = JSON.parse(JSON.stringify(vm.formData));

    const config = vm.buildConfig();
    vm.applyConfig(
      JSON.stringify(config),
      expected.knowledgeIds,
      expected.mcpServerIds,
    );

    expect(vm.formData).toEqual(expected);
  });

  it('对话模型只列出 Chat 类型，已保存但不可用的模型保留占位', async () => {
    api.aiModelList.mockResolvedValue({
      rows: [
        { displayName: '主模型', modelKey: 'chat-main' },
        { displayName: '向量模型', modelKey: 'embed', modelType: 'Embedding' },
        { displayName: '重排模型', modelKey: 'rerank', modelType: 'Rerank' },
      ],
    });
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;

    expect(vm.modelOptions).toEqual([
      { label: '主模型（chat-main）', value: 'chat-main' },
    ]);

    vm.formData.modelKey = 'retired-model';
    expect(vm.modelOptions[vm.modelOptions.length - 1]).toEqual({
      label: '模型 retired-model（不可用）',
      value: 'retired-model',
    });
  });

  it('提示词缺失时保留不可用占位而不是只显示裸 key', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;

    expect(vm.promptOptions).toEqual([
      { label: '提示词 system.assistant（不可用）', value: 'system.assistant' },
    ]);
  });

  it('内联新建提示词后刷新下拉并选中新提示词，平台槽位仍然不出现', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;

    api.aiPromptList.mockResolvedValueOnce({
      rows: [
        { isSlot: false, name: '客服提示词', promptKey: 'chat.service' },
        { isSlot: true, name: '检索查询改写', promptKey: 'rag.query.condense' },
      ],
    });
    vm.openPromptCreate();
    expect(state.promptModalApi.open).toHaveBeenCalledTimes(1);

    await vm.handlePromptCreated('chat.service');

    expect(api.aiPromptList).toHaveBeenCalledWith(
      expect.objectContaining({ isSlot: false }),
    );
    expect(vm.promptOptions).toEqual([
      { label: '客服提示词（chat.service）', value: 'chat.service' },
    ]);
    expect(vm.formData.promptKey).toBe('chat.service');
    expect(vm.formData.promptVersion).toBeNull();
  });

  it('校验失败时切到出错字段所在页并阻止提交', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    state.validate.mockRejectedValueOnce({
      errorFields: [{ name: ['modelKey'] }, { name: ['promptKey'] }],
    });

    await (wrapper.vm as any).handleConfirm();

    expect((wrapper.vm as any).activeTab).toBe('runtime');
    expect((wrapper.vm as any).validationError).toContain('2');
    expect(api.aiAgentUpdateDraft).not.toHaveBeenCalled();
  });

  it('新增保存后引导发布，确认后抛出发布事件', async () => {
    state.modalApi.getData.mockReturnValue({});
    api.aiAgentSaveDraft.mockResolvedValue({
      agentId: 'agent-2',
      agentVersionId: 'draft-2',
      versionNo: 1,
    });
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    Object.assign((wrapper.vm as any).formData, {
      agentKey: 'support-agent',
      name: '客服助手',
      modelKey: 'chat-main',
      promptKey: 'system.assistant',
    });

    await (wrapper.vm as any).handleConfirm();

    expect(state.confirm).toHaveBeenCalledTimes(1);
    const [options] = state.confirm.mock.calls[0] as [{ onOk: () => void }];
    options.onOk();
    expect(wrapper.emitted('publish')?.[0]).toEqual(['agent-2']);
  });

  it('详情加载失败时复位表单并关窗，避免把上一实体配置写回', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    expect((wrapper.vm as any).formData.agentKey).toBe('knowledge-assistant');

    api.aiAgentInfo.mockRejectedValueOnce(new Error('boom'));
    state.modalApi.getData.mockReturnValue({ agentId: 'agent-2' });
    await state.modalOptions.onOpenChange(true);

    expect((wrapper.vm as any).formData.agentKey).toBe('');
    expect((wrapper.vm as any).isUpdate).toBe(false);
    expect(state.modalApi.close).toHaveBeenCalled();
  });

  it('关闭知识召回时联动清除严格无命中', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;
    vm.formData.strictNoHit = true;

    vm.handleRecallChange(false);

    expect(vm.formData.strictNoHit).toBe(false);
  });

  it('分层编排下引用深度随往返保持，越界值被前端规则拦截', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;

    // 默认 8；buildConfig 原样提交，applyConfig 从快照回填
    expect(vm.formData.maxReferenceDepth).toBe(8);
    const config = vm.buildConfig();
    expect(config.orchestration.maxReferenceDepth).toBe(8);

    vm.formData.maxReferenceDepth = 4;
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
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;
    vm.formData.mode = 'hierarchical';
    vm.formData.subAgentIds = [];

    const requiredRule = vm.formRules.subAgentIds[0];
    await expect(requiredRule.validator({}, [])).rejects.toThrow();

    await expect(requiredRule.validator({}, [700])).resolves.toBeUndefined();
    vm.formData.mode = 'single';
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
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;

    expect(vm.invalidMcpIds).toEqual(['9002']);
    // 已停用 / 已删除 / 不存在的版本算失效；可升级的旧版本 101 不算
    expect(vm.invalidSkillVersionIds).toEqual(['103', '104', '105']);
    expect(vm.invalidSubAgentIds).toEqual(['67']);
    expect(vm.invalidReferenceCount).toBe(5);

    vm.clearInvalidReferences();

    expect(vm.formData.mcpServerIds).toEqual(['9001']);
    expect(vm.formData.skillVersionIds).toEqual(['101']);
    expect(vm.formData.subAgentIds).toEqual(['66']);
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
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;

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

    expect(vm.formData.skillVersionIds).toEqual(['102']);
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
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;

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
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;

    vm.skillKeys = ['101', '102'];

    expect(vm.formData.skillVersionIds).toEqual(['102']);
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
          roleIds: ['5'],
          source: '技能',
          toolKey: 'skill:package-a',
        },
        {
          name: 'package-b',
          roleIds: [],
          source: '技能',
          toolKey: 'skill:package-b',
        },
      ],
    });

    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;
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
          source: '内置',
          requiresGrant: false,
          roleIds: [],
          toolKey: 'builtin:get_current_user',
        },
        {
          name: 'search_docs',
          displayName: '文档检索',
          description: '检索文档',
          source: '业务',
          requiresGrant: true,
          roleIds: ['5'],
          toolKey: 'business:search_docs',
        },
        {
          name: 'denied_tool',
          displayName: '',
          description: '',
          source: '业务',
          requiresGrant: true,
          roleIds: [],
          toolKey: 'business:denied_tool',
        },
        {
          name: 'skill_demo',
          displayName: '技能',
          description: '',
          source: '技能',
          requiresGrant: true,
          roleIds: [],
          toolKey: 'skill:demo',
        },
        {
          name: 'agent_1',
          displayName: '子智能体',
          description: '',
          source: '子智能体',
          requiresGrant: true,
          roleIds: [],
          toolKey: 'agent:1',
        },
        {
          name: 'mcp_tool',
          displayName: 'MCP 工具',
          description: '',
          source: 'MCP',
          requiresGrant: true,
          roleIds: [],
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
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;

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
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    state.validate.mockRejectedValueOnce({
      errorFields: [{ name: ['mcpServerIds'] }],
    });

    await (wrapper.vm as any).handleConfirm();

    expect((wrapper.vm as any).activeTab).toBe('skills');
    expect((wrapper.vm as any).skillSubTab).toBe('mcp');
    expect(api.aiAgentUpdateDraft).not.toHaveBeenCalled();
  });
});
