import { mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import AgentDraftModal from '../agent-draft-modal.vue';

const api = vi.hoisted(() => ({
  aiAgentConfigSchema: vi.fn(),
  aiAgentInfo: vi.fn(),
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
  warning: vi.fn(),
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
vi.mock('@mud/foundation', () => ({ FORM_LABEL_COL: {} }));
vi.mock('@/components', () => ({
  useVbenModal: (options: any) => {
    state.modalOptions = options;
    return [
      {
        name: 'BasicModal',
        props: ['title', 'width'],
        setup(_: unknown, { slots }: any) {
          return () => slots.default?.();
        },
      },
      state.modalApi,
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
        expose({ validate: vi.fn().mockResolvedValue(true) });
        return () => slots.default?.();
      },
    },
    FormItem: {
      name: 'AntFormItem',
      props: ['extra', 'label', 'name', 'rules'],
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
  state.modalApi.getData.mockReturnValue({ agentId: 'agent-1' });
  api.aiModelList.mockResolvedValue({ rows: [] });
  api.aiPromptList.mockResolvedValue({ rows: [] });
  api.aiKnowledgeList.mockResolvedValue({ rows: [] });
  api.aiMcpServerList.mockResolvedValue({ rows: [] });
  api.getAiToolList.mockResolvedValue({ items: [] });
  api.aiAgentConfigSchema.mockResolvedValue({ properties: {} });
  api.aiAgentInfo.mockResolvedValue({
    agentKey: 'knowledge-assistant',
    description: '保留说明',
    draftVersionId: 'draft-1',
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
      pageSize: 50,
      status: '0',
    });
    expect((wrapper.vm as any).knowledgeOptions).toEqual([
      { label: '产品知识', value: '701' },
      { label: '知识库 #700（不可用）', value: '700' },
    ]);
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
      name: '客服助手',
      modelKey: 'chat-main',
      promptKey: 'system.assistant',
      visibleDomains: ['biz', 'app'],
    });
    await (wrapper.vm as any).handleConfirm();

    expect(api.aiAgentSaveDraft).toHaveBeenCalledWith(
      expect.objectContaining({
        agentKey: 'support-agent',
        name: '客服助手',
        visibleDomains: 'biz,app',
        config: expect.objectContaining({ mode: 'single' }),
      }),
    );
    expect(api.aiAgentUpdateDraft).not.toHaveBeenCalled();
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
});
