import type { AgentDraftTranslate } from '../agent-draft-context';

import { reactive } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { getDefaultValues } from '../agent-draft-config';
import { useAgentOptions } from '../use-agent-options';

const api = vi.hoisted(() => ({
  aiAgentConfigSchema: vi.fn(),
  aiAgentList: vi.fn(),
  aiMcpServerList: vi.fn(),
  aiModelList: vi.fn(),
  aiPromptList: vi.fn(),
  aiSkillBindInfo: vi.fn(),
  aiSkillList: vi.fn(),
  getAiToolList: vi.fn(),
}));

vi.mock('@/api/ai/agent', () => ({
  aiAgentConfigSchema: (...args: unknown[]) => api.aiAgentConfigSchema(...args),
  aiAgentList: (...args: unknown[]) => api.aiAgentList(...args),
}));
vi.mock('@/api/ai/mcp-server', () => ({
  aiMcpServerList: (...args: unknown[]) => api.aiMcpServerList(...args),
}));
vi.mock('@/api/ai/model', () => ({
  aiModelList: (...args: unknown[]) => api.aiModelList(...args),
}));
vi.mock('@/api/ai/prompt', () => ({
  aiPromptList: (...args: unknown[]) => api.aiPromptList(...args),
}));
vi.mock('@/api/ai/skill', () => ({
  aiSkillBindInfo: (...args: unknown[]) => api.aiSkillBindInfo(...args),
  aiSkillList: (...args: unknown[]) => api.aiSkillList(...args),
}));
vi.mock('@/api/ai/tool', () => ({
  getAiToolList: (...args: unknown[]) => api.getAiToolList(...args),
}));

const t: AgentDraftTranslate = (key) => key;

function createOptions(
  getContext: () => { currentAgentId?: string; isUpdate: boolean } = () => ({
    currentAgentId: undefined,
    isUpdate: false,
  }),
) {
  const form = reactive(getDefaultValues());
  const options = useAgentOptions(form, getContext, t);
  return { form, options };
}

describe('use-agent-options', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    Object.defineProperty(window, 'message', {
      configurable: true,
      value: { warning: vi.fn() },
    });
    api.aiAgentConfigSchema.mockResolvedValue({ properties: {} });
    api.aiAgentList.mockResolvedValue({ rows: [], total: 0 });
    api.aiMcpServerList.mockResolvedValue({ rows: [] });
    api.aiModelList.mockResolvedValue({ rows: [] });
    api.aiPromptList.mockResolvedValue({ rows: [] });
    api.aiSkillBindInfo.mockResolvedValue([]);
    api.aiSkillList.mockResolvedValue({ rows: [], total: 0 });
    api.getAiToolList.mockResolvedValue({ items: [] });
  });

  it('按类型拆分模型并过滤子智能体候选，加载完成后才做失效判定', async () => {
    api.aiModelList.mockResolvedValue({
      rows: [
        { displayName: '主模型', modelKey: 'chat-main' },
        { displayName: '向量模型', modelKey: 'embed', modelType: 'Embedding' },
        { displayName: '重排模型', modelKey: 'rerank', modelType: 'Rerank' },
      ],
    });
    api.aiMcpServerList.mockResolvedValue({
      rows: [{ endpoint: 'http://mcp', id: '9001', name: 'docs' }],
    });
    api.aiSkillList.mockResolvedValue({
      rows: [
        {
          activeReferenceCount: 0,
          description: '',
          id: 'skill-1',
          latestVersionId: 'v5',
          latestVersionNo: 5,
          name: '检索',
          resourceCount: 0,
          sha256: '',
          sizeBytes: 0,
          status: '0',
          versionCount: 5,
        },
      ],
      total: 1,
    });
    api.aiAgentList.mockResolvedValue({
      rows: [
        {
          id: 'agent-1',
          isBuiltIn: false,
          name: '自身',
          publishedVersionId: 'pub-1',
        },
        {
          id: 'agent-2',
          isBuiltIn: false,
          name: '可引用',
          publishedVersionId: 'pub-2',
        },
        {
          id: 'agent-3',
          isBuiltIn: false,
          name: '未发布',
          publishedVersionId: null,
        },
      ],
      total: 3,
    });

    const { options } = createOptions(() => ({
      currentAgentId: 'agent-1',
      isUpdate: true,
    }));
    expect(options.optionsReady.value).toBe(false);

    await options.loadOptions();

    expect(options.chatModelList.value).toEqual([
      { label: '主模型（chat-main）', value: 'chat-main' },
    ]);
    expect(options.rerankModelOptions.value).toEqual([
      { label: '重排模型（rerank）', value: 'rerank' },
    ]);
    expect(options.mcpServers.value).toHaveLength(1);
    expect(options.subAgentOptions.value).toEqual([
      { label: '可引用', value: 'agent-2' },
    ]);
    expect(options.optionsReady.value).toBe(true);
  });

  it('已保存但不可用的模型与提示词保留占位，不静默清空引用', async () => {
    api.aiModelList.mockResolvedValue({ rows: [] });
    api.aiPromptList.mockResolvedValue({ rows: [] });

    const { form, options } = createOptions();
    await options.loadOptions();

    form.modelKey = 'retired-model';
    form.promptKey = 'deleted.prompt';

    expect(options.modelOptions.value.at(-1)).toEqual({
      label: 'pages.ai.agent.modelUnavailable',
      value: 'retired-model',
    });
    expect(options.promptOptions.value.at(-1)).toEqual({
      label: 'pages.ai.agent.promptUnavailable',
      value: 'deleted.prompt',
    });
  });

  it('解析绑定版本并支持单版本升级，旧版本引用被替换为最新版本', async () => {
    api.aiSkillList.mockResolvedValue({
      rows: [
        {
          activeReferenceCount: 0,
          description: '',
          id: 'skill-1',
          latestVersionId: 'v5',
          latestVersionNo: 5,
          name: '检索',
          resourceCount: 0,
          sha256: '',
          sizeBytes: 0,
          status: '0',
          versionCount: 5,
        },
      ],
      total: 1,
    });
    api.aiSkillBindInfo.mockResolvedValue([
      {
        deleted: false,
        description: '旧版',
        latestVersionId: 'v5',
        latestVersionNo: 5,
        skillId: 'skill-1',
        skillName: '检索',
        skillStatus: '0',
        versionId: 'v3',
        versionNo: 3,
      },
    ]);

    const { form, options } = createOptions();
    form.skillVersionIds = ['v3'];
    await options.loadOptions();
    await options.resolveSkillBindings();

    expect(api.aiSkillBindInfo).toHaveBeenCalledWith(['v3']);
    expect(options.invalidSkillVersionIds.value).toEqual([]);

    const outdated = options.skillCards.value.find(
      (card) => card.value === 'v3',
    );
    expect(outdated).toMatchObject({ latestVersionId: 'v5', outdated: true });
    if (!outdated) {
      throw new Error('缺少旧版本技能卡片');
    }

    options.upgradeSkill(outdated);
    expect(form.skillVersionIds).toEqual(['v5']);
  });

  it('部分选项接口失败不阻塞打开，仅提示并继续就绪', async () => {
    api.aiModelList.mockRejectedValue(new Error('forbidden'));
    api.aiSkillList.mockRejectedValue(new Error('forbidden'));

    const { options } = createOptions();
    await options.loadOptions();

    expect(options.chatModelList.value).toEqual([]);
    expect(options.skills.value).toEqual([]);
    expect(options.optionsReady.value).toBe(true);
    expect(window.message.warning).toHaveBeenCalled();
  });
});
