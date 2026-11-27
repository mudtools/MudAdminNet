import { mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import AgentVersionModal from '../agent-version-modal.vue';

const api = vi.hoisted(() => ({
  aiAgentArchive: vi.fn(),
  aiAgentCompare: vi.fn(),
  aiAgentDiscardDraft: vi.fn(),
  aiAgentInfo: vi.fn(),
  aiAgentRollback: vi.fn(),
  aiAgentVersionInfo: vi.fn(),
  aiAgentVersions: vi.fn(),
}));

const state = vi.hoisted(() => ({
  confirm: vi.fn(),
  modalApi: {
    getData: vi.fn(),
  },
  modalOptions: null as any,
}));

vi.mock('@/api/ai/agent', () => api);
vi.mock('@/components', () => ({
  JsonPreview: {
    name: 'JsonPreview',
    setup: () => () => null,
  },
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
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string) => ({
    name,
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  });
  return {
    Button: passthrough('AntButton'),
    Select: passthrough('AntSelect'),
    Spin: passthrough('AntSpin'),
    Table: passthrough('AntTable'),
    Tag: passthrough('AntTag'),
  };
});

beforeEach(() => {
  vi.clearAllMocks();
  state.modalOptions = null;
  state.modalApi.getData.mockReturnValue({
    agentId: 'agent-1',
    name: '知识助手',
  });
  api.aiAgentVersions.mockResolvedValue([]);
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm: state.confirm },
  });
});

describe('智能体版本快照与草稿', () => {
  it('快照知识标识使用接口字符串避免雪花精度丢失', async () => {
    api.aiAgentVersionInfo.mockResolvedValue({
      configJson: JSON.stringify({
        knowledge: { ids: [1761400000000001500] },
      }),
      id: 'draft-1',
      knowledgeIds: ['1761400000000001661'],
      version: 3,
    });
    const wrapper = mount(AgentVersionModal, {
      global: { directives: { access: {} } },
    });

    await (wrapper.vm as any).handleView({ id: 'draft-1', versionNo: 1 });

    expect((wrapper.vm as any).snapshot.knowledge.ids).toEqual([
      '1761400000000001661',
    ]);
  });

  it('丢弃草稿提交父智能体与草稿版本 CAS 并刷新列表', async () => {
    api.aiAgentDiscardDraft.mockResolvedValue(undefined);
    const wrapper = mount(AgentVersionModal, {
      global: { directives: { access: {} } },
    });
    await state.modalOptions.onOpenChange(true);

    await (wrapper.vm as any).handleDiscard({
      id: 'draft-1',
      status: 'Draft',
      version: 3,
      versionNo: 1,
    });
    const confirmOptions = state.confirm.mock.calls[0]?.[0];
    await confirmOptions?.onOk();

    expect(api.aiAgentDiscardDraft).toHaveBeenCalledWith('agent-1', {
      agentVersionId: 'draft-1',
      version: 3,
    });
    expect(api.aiAgentVersions).toHaveBeenCalledTimes(2);
  });
});

describe('智能体版本回滚', () => {
  it('提交智能体当前 Version，而不是源版本记录 Version', async () => {
    api.aiAgentInfo.mockResolvedValue({ id: 'agent-1', version: 7 });
    api.aiAgentRollback.mockResolvedValue({
      agentId: 'agent-1',
      agentVersionId: 'draft-3',
      versionNo: 3,
    });
    const wrapper = mount(AgentVersionModal, {
      global: {
        directives: { access: {} },
      },
    });
    await state.modalOptions.onOpenChange(true);

    await (wrapper.vm as any).handleRollback({
      id: 'source-2',
      status: 'Published',
      version: 3,
      versionNo: 2,
    });
    const confirmOptions = state.confirm.mock.calls[0]?.[0];
    expect(confirmOptions).toBeDefined();
    await confirmOptions?.onOk();

    expect(api.aiAgentInfo).toHaveBeenCalledWith('agent-1');
    expect(api.aiAgentRollback).toHaveBeenCalledWith('agent-1', {
      agentVersion: 7,
      sourceVersionId: 'source-2',
    });
  });
});
