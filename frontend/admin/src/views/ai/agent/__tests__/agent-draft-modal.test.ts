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
  confirm: vi.fn(),
  validate: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('@/views/ai/prompt/prompt-modal.vue', () => ({
  default: { name: 'PromptModal' },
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
vi.mock('@/api/ai/tool', () => ({ getAiToolList: api.getAiToolList }));
vi.mock('@mud/foundation', () => ({
  FORM_LABEL_COL: {},
  formLabelCol: (width = 100) => ({ style: { width: `${width}px` } }),
}));
vi.mock('@/components', () => ({
  useVbenModal: (options: any) => {
    // 组件内有两次调用：智能体弹窗本体 + 内联提示词弹窗，按调用顺序区分
    const isAgentModal = state.modalOptions === null;
    if (isAgentModal) {
      state.modalOptions = options;
    } else {
      state.promptModalOptions = options;
    }
    return [
      {
        name: isAgentModal ? 'BasicModal' : 'PromptModalHost',
        props: ['title', 'width'],
        setup(_: unknown, { slots }: any) {
          return () => slots.default?.();
        },
      },
      isAgentModal ? state.modalApi : state.promptModalApi,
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
    Tabs: {
      name: 'AntTabs',
      props: ['activeKey', 'size'],
      setup(_: unknown, { slots }: any) {
        return () => slots.default?.();
      },
    },
    TabPane: passthrough('AntTabPane', ['tab', 'forceRender']),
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
  state.validate.mockReset();
  state.validate.mockResolvedValue(true);
  state.modalApi.getData.mockReturnValue({ agentId: 'agent-1' });
  api.aiModelList.mockResolvedValue({ rows: [] });
  api.aiPromptList.mockResolvedValue({ rows: [] });
  api.aiKnowledgeList.mockResolvedValue({ rows: [] });
  api.aiMcpServerList.mockResolvedValue({ rows: [] });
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

  it('读取启用知识库并保留已有不可用引用', async () => {
    api.aiKnowledgeList.mockResolvedValue({
      rows: [{ id: '701', name: '产品知识' }],
    });
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    expect(api.aiKnowledgeList).toHaveBeenCalledWith({
      pageNum: 1,
      pageSize: 500,
      status: '0',
    });
    expect((wrapper.vm as any).knowledgeOptions).toEqual([
      { label: '产品知识', value: '701' },
      { label: '知识库 #700（不可用）', value: '700' },
    ]);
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
    expect((wrapper.vm as any).mcpServerOptions).toEqual([
      {
        label: 'docs（http://127.0.0.1:5100/mcp）',
        value: '9001',
      },
      { label: 'MCP 服务 #9002（不可用）', value: '9002' },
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

    expect((wrapper.vm as any).formData).toMatchObject({
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
    });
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

  it('知识库未取满全集时不把已选引用误标为不可用', async () => {
    api.aiKnowledgeList.mockResolvedValue({
      rows: [{ id: '701', name: '产品知识' }],
      total: 800,
    });
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    expect((wrapper.vm as any).knowledgeOptions).toEqual([
      { label: '产品知识', value: '701' },
      { label: '知识库 #700', value: '700' },
    ]);
  });

  it('关闭知识召回时联动清除严格无命中', async () => {
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);
    const vm = wrapper.vm as any;
    vm.formData.strictNoHit = true;

    vm.handleRecallChange(false);

    expect(vm.formData.strictNoHit).toBe(false);
  });
});
