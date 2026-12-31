import type { AiAgent } from '@/api/ai/agent/model';

import type { VNode } from 'vue';

import {
  aiAgentPublish,
  aiAgentPublishCheck,
  aiAgentVersionInfo,
} from '@/api/ai/agent';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { publishAgent } from '../publish-action';

vi.mock('@/api/ai/agent', () => ({
  aiAgentPublish: vi.fn(),
  aiAgentPublishCheck: vi.fn(),
  aiAgentVersionInfo: vi.fn(),
}));

const t = (key: string) => key;

function createAgent(overrides: Partial<AiAgent> = {}): AiAgent {
  return {
    agentKey: 'demo-agent',
    draftVersionId: 9001,
    id: 77,
    isBuiltIn: false,
    name: '演示智能体',
    status: '0',
    ...overrides,
  };
}

function collectNodes(node: unknown, output: VNode[] = []): VNode[] {
  if (!node || typeof node !== 'object') {
    return output;
  }
  const candidate = node as { children?: unknown; type?: unknown };
  if (
    typeof candidate.type === 'string' ||
    (typeof candidate.type === 'object' && candidate.type !== null)
  ) {
    output.push(node as VNode);
  }
  if (Array.isArray(candidate.children)) {
    for (const child of candidate.children) {
      collectNodes(child, output);
    }
  } else if (candidate.children && typeof candidate.children === 'object') {
    collectNodes((candidate.children as { default?: unknown }).default, output);
  }
  return output;
}

describe('智能体发布动作', () => {
  const confirmOptions: { content?: unknown; onOk?: () => Promise<void> } = {};
  let pushed: string[];

  beforeEach(() => {
    vi.clearAllMocks();
    confirmOptions.content = undefined;
    confirmOptions.onOk = undefined;
    pushed = [];

    Object.defineProperty(window, 'message', {
      configurable: true,
      value: { error: vi.fn(), warning: vi.fn() },
    });
    Object.defineProperty(window, 'modal', {
      configurable: true,
      value: {
        confirm: vi.fn((_options: typeof confirmOptions) => {
          confirmOptions.content = _options.content;
          confirmOptions.onOk = _options.onOk;
        }),
        error: vi.fn(),
      },
    });

    vi.mocked(aiAgentVersionInfo).mockResolvedValue({
      agentId: 77,
      configHash: 'hash',
      configJson: '{}',
      id: 9001,
      knowledgeIds: [],
      mcpServerIds: [],
      skillVersionIds: [],
      status: 'Draft',
      subAgentIds: [],
      version: 4,
      versionNo: 3,
    });
  });

  it('无草稿版本时提示且不做体检与发布', async () => {
    await publishAgent(createAgent({ draftVersionId: null }), deps());

    expect(window.message.warning).toHaveBeenCalledWith(
      'pages.ai.agent.notPublishableDraft',
    );
    expect(aiAgentVersionInfo).not.toHaveBeenCalled();
    expect(aiAgentPublishCheck).not.toHaveBeenCalled();
    expect(aiAgentPublish).not.toHaveBeenCalled();
  });

  it('草稿版本缺少乐观锁版本号时提示并中止', async () => {
    vi.mocked(aiAgentVersionInfo).mockResolvedValue({
      agentId: 77,
      configHash: 'hash',
      configJson: '{}',
      id: 9001,
      knowledgeIds: [],
      mcpServerIds: [],
      skillVersionIds: [],
      status: 'Draft',
      subAgentIds: [],
      version: null,
      versionNo: 3,
    });

    await publishAgent(createAgent(), deps());

    expect(window.message.warning).toHaveBeenCalledWith(
      'pages.ai.agent.draftVersionMissing',
    );
    expect(aiAgentPublishCheck).not.toHaveBeenCalled();
    expect(aiAgentPublish).not.toHaveBeenCalled();
  });

  it('存在阻断项时弹错误框且不进入确认发布', async () => {
    vi.mocked(aiAgentPublishCheck).mockResolvedValue({
      issues: [
        { code: 'prompt_missing', level: 'blocking', message: '缺少提示词' },
      ],
    });

    await publishAgent(createAgent(), deps());

    expect(window.modal.error).toHaveBeenCalledTimes(1);
    expect(window.modal.confirm).not.toHaveBeenCalled();
    expect(aiAgentPublish).not.toHaveBeenCalled();
  });

  it('技能依赖工具未授权时展示跳转授权页入口并在点击后路由', async () => {
    vi.mocked(aiAgentPublishCheck).mockResolvedValue({
      issues: [
        {
          code: 'skill_tool_not_granted',
          level: 'warning',
          message: '技能依赖工具 doc:read 未授权',
        },
      ],
    });

    await publishAgent(createAgent(), deps());
    const onOk = confirmOptions.onOk;
    if (!onOk) {
      throw new Error('未进入发布确认');
    }

    const nodes = collectNodes(confirmOptions.content);
    const links = nodes.filter(
      (node) => String(node.props?.href ?? '') === '/ai/tool',
    );
    expect(links).toHaveLength(1);
    expect(
      nodes.some((node) => node.children === '· 技能依赖工具 doc:read 未授权'),
    ).toBe(true);

    const link = links.at(0);
    if (!link) {
      throw new Error('缺少预期的授权跳转链接');
    }
    const event = { preventDefault: vi.fn() } as unknown as MouseEvent;
    link.props?.onClick?.(event);

    expect(event.preventDefault).toHaveBeenCalled();
    expect(pushed).toEqual(['/ai/tool']);

    vi.mocked(aiAgentPublish).mockResolvedValue(undefined);
    await onOk();

    expect(aiAgentPublish).toHaveBeenCalledWith(77, {
      agentVersionId: 9001,
      version: 4,
    });
  });

  it('普通告警仅展示文案不出现授权跳转', async () => {
    vi.mocked(aiAgentPublishCheck).mockResolvedValue({
      issues: [
        { code: 'model_disabled', level: 'warning', message: '模型已停用' },
      ],
    });

    await publishAgent(createAgent(), deps());

    const nodes = collectNodes(confirmOptions.content);
    expect(nodes.some((node) => node.props?.href)).toBe(false);
    expect(nodes.some((node) => node.children === '· 模型已停用')).toBe(true);
  });

  it('阻断项携带节点标识时渲染为可点击条目并定位到对应节点', async () => {
    const destroy = vi.fn();
    const errorOptions: { content?: unknown } = {};
    vi.mocked(window.modal.error).mockImplementation(((options: {
      content?: unknown;
    }) => {
      errorOptions.content = options.content;
      return { destroy };
    }) as unknown as typeof window.modal.error);
    vi.mocked(aiAgentPublishCheck).mockResolvedValue({
      issues: [
        {
          code: 'node_model_missing',
          field: 'params.modelKey',
          level: 'blocking',
          message: '节点缺少模型',
          nodeId: 'llm_1',
        },
      ],
    });
    const locate = vi.fn();

    await publishAgent(createAgent(), {
      ...deps(),
      onLocateNode: locate,
    });

    const nodes = collectNodes(errorOptions.content);
    const link = nodes.find(
      (node) =>
        String(node.children ?? '').includes('节点缺少模型') &&
        typeof node.props?.onClick === 'function',
    );
    if (!link) {
      throw new Error('缺少节点定位链接');
    }
    const event = { preventDefault: vi.fn() } as unknown as MouseEvent;
    link.props?.onClick?.(event);

    expect(event.preventDefault).toHaveBeenCalled();
    expect(destroy).toHaveBeenCalledTimes(1);
    expect(locate).toHaveBeenCalledWith('llm_1');
  });

  it('发布执行失败时给出明确提示并保持确认框可重试', async () => {
    vi.mocked(aiAgentPublishCheck).mockResolvedValue({ issues: [] });
    vi.mocked(aiAgentPublish).mockRejectedValue(new Error('boom'));

    await publishAgent(createAgent(), deps());
    const onOk = confirmOptions.onOk;
    if (!onOk) {
      throw new Error('未进入发布确认');
    }

    await expect(onOk()).rejects.toThrow('boom');
    expect(window.message.error).toHaveBeenCalledWith(
      'pages.ai.agent.publishFailed',
    );
  });

  it('无告警时按常规确认文案发布', async () => {
    vi.mocked(aiAgentPublishCheck).mockResolvedValue({ issues: [] });

    await publishAgent(createAgent(), deps());

    expect(String(confirmOptions.content)).toBe(
      'pages.ai.agent.publishConfirm',
    );
  });

  function deps() {
    return {
      refresh: vi.fn(async () => undefined),
      router: {
        push: (target: string) => {
          pushed.push(target);
        },
      },
      t,
    };
  }
});
