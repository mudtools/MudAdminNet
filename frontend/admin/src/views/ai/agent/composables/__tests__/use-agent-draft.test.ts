import type {
  AgentDraftTranslate,
  AgentOptionsApi,
} from '../agent-draft-context';

import { reactive } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { getDefaultValues } from '../agent-draft-config';
import { useAgentDraft } from '../use-agent-draft';

vi.mock('@/api/ai/agent', () => ({
  aiAgentInfo: vi.fn(),
  aiAgentList: vi.fn(),
  aiAgentSaveDraft: vi.fn(),
  aiAgentUpdateDraft: vi.fn(),
  aiAgentVersionInfo: vi.fn(),
}));

const t: AgentDraftTranslate = (key) => key;

function createDraft(overrides: Record<string, number> = {}) {
  const form = reactive(getDefaultValues());
  const options = {
    loadOptions: vi.fn(async () => undefined),
    refreshPrompts: vi.fn(async () => undefined),
    resetSearch: vi.fn(),
    resolveSkillBindings: vi.fn(async () => undefined),
    schemaItemLimit: (
      _path: string[],
      _field: string,
      _key: 'maxLength',
      fallback: number,
    ) => fallback,
    schemaLimit: (
      _path: string[],
      _field: string,
      key: 'maximum' | 'maxItems' | 'maxLength' | 'minimum',
      fallback: number,
    ) => overrides[key] ?? fallback,
  } as unknown as AgentOptionsApi;

  const callbacks = {
    close: vi.fn(async () => undefined),
    lock: vi.fn(),
    onPublish: vi.fn(),
    onReload: vi.fn(),
  };

  const draft = useAgentDraft(form, options, t, callbacks);
  return { callbacks, draft, form, options };
}

describe('use-agent-draft', () => {
  beforeEach(() => {
    Object.defineProperty(window, 'message', {
      configurable: true,
      value: { warning: vi.fn() },
    });
    Object.defineProperty(window, 'modal', {
      configurable: true,
      value: { confirm: vi.fn(), error: vi.fn() },
    });
  });

  it('默认表单经 buildConfig/applyConfig 往返后字段不漂移', () => {
    const { draft, form } = createDraft();
    const expected = JSON.parse(JSON.stringify(form));

    const config = draft.buildConfig();
    draft.applyConfig(
      JSON.stringify(config),
      expected.knowledgeIds,
      expected.mcpServerIds,
      expected.subAgentIds,
      expected.skillVersionIds,
    );

    expect(form).toEqual(expected);
  });

  it('应用快照时保留父资产字段，并以关系表入参覆盖快照内旧引用', () => {
    const { draft, form } = createDraft();
    Object.assign(form, {
      agentKey: 'knowledge-assistant',
      description: '说明',
      icon: 'lucide:bot',
      name: '知识助手',
      status: '1',
      visibleDomains: ['biz'],
    });

    draft.applyConfig(
      JSON.stringify({
        basic: { chatMode: 'plan' },
        modelKey: 'chat-main',
        prompt: { promptKey: 'system.assistant', version: 4 },
      }),
      ['700'],
      ['9001'],
      ['sub-1'],
      ['v1'],
    );

    expect(form).toMatchObject({
      agentKey: 'knowledge-assistant',
      description: '说明',
      icon: 'lucide:bot',
      name: '知识助手',
      status: '1',
      visibleDomains: ['biz'],
      chatMode: 'plan',
      knowledgeIds: ['700'],
      mcpServerIds: ['9001'],
      subAgentIds: ['sub-1'],
      skillVersionIds: ['v1'],
    });
  });

  it('数值校验以 Schema 区间为准并在越界时给出提示', async () => {
    const { draft } = createDraft({ maximum: 1.5, minimum: 0.1 });
    const rule = draft.numericRules.value.temperature?.at(0);
    if (!rule) {
      throw new Error('温度校验规则缺失');
    }
    const validator = (
      rule as unknown as {
        validator: (_rule: unknown, value: null | number) => Promise<void>;
      }
    ).validator;

    await expect(validator({}, 0.5)).resolves.toBeUndefined();
    await expect(validator({}, 2)).rejects.toThrow(
      'pages.ai.agent.numberRange',
    );
  });

  it('打开新建时复位工作区并切回新增标题', async () => {
    const { callbacks, draft, form } = createDraft();
    form.name = '遗留内容';

    await draft.open(undefined, callbacks.close);

    expect(draft.isUpdate.value).toBe(false);
    expect(draft.title.value).toBe('pages.ai.agent.addTitle');
    expect(draft.loading.value).toBe(false);
    expect(draft.activeTab.value).toBe('basic');
    expect(form.name).toBe('');
    expect(callbacks.close).not.toHaveBeenCalled();
  });
});
