import { mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import AgentDraftModal from '../agent-draft-modal.vue';

const api = vi.hoisted(() => ({
  aiAgentConfigSchema: vi.fn(),
  aiAgentInfo: vi.fn(),
  aiAgentSaveDraft: vi.fn(),
  aiAgentUpdateDraft: vi.fn(),
  aiAgentVersionInfo: vi.fn(),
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
  },
  modalOptions: null as any,
  warning: vi.fn(),
}));

vi.mock('@/api/ai/agent', () => api);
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
  const passthrough = (name: string) => ({
    name,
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
      props: ['label', 'name'],
      setup(_: unknown, { slots }: any) {
        return () => slots.default?.();
      },
    },
    Switch: passthrough('AntSwitch'),
  };
});

const configJson = JSON.stringify({
  mode: 'single',
  modelKey: 'chat-main',
  prompt: { promptKey: 'system.assistant', version: 1 },
  knowledge: { ids: ['700'], recall: 'always', topK: 3, threshold: 0.4 },
  skills: { mcpServerIds: ['mcp-docs'], toolNames: ['search'] },
  basic: { backgroundImg: '/background.png', webSearch: true },
});

beforeEach(() => {
  vi.clearAllMocks();
  state.modalOptions = null;
  state.modalApi.getData.mockReturnValue({ agentId: 'agent-1' });
  api.aiModelList.mockResolvedValue({ rows: [] });
  api.aiPromptList.mockResolvedValue({ rows: [] });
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
      mcpServerIds: ['mcp-docs'],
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
          skills: expect.objectContaining({ mcpServerIds: ['mcp-docs'] }),
        }),
        description: '保留说明',
        name: '知识助手',
        status: '1',
        version: 7,
      }),
    );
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

  it.each([undefined, '{'])('空或损坏配置 %s 不得清空父资产字段', (json) => {
    const wrapper = mountModal();
    (wrapper.vm as any).formData = {
      ...(wrapper.vm as any).formData,
      agentKey: 'knowledge-assistant',
      description: '保留说明',
      name: '知识助手',
      status: '1',
    };

    (wrapper.vm as any).applyConfig(json);

    expect((wrapper.vm as any).formData).toMatchObject({
      agentKey: 'knowledge-assistant',
      description: '保留说明',
      name: '知识助手',
      status: '1',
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
});
