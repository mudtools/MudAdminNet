import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useOrchestrationTrial } from '../use-orchestration-trial';

function createHarness(options: { saveOk?: boolean } = {}) {
  const sideEffects: string[] = [];
  const saveNow = vi.fn(async () => {
    sideEffects.push('save');
    return {
      conflict: false,
      created: false,
      ok: options.saveOk ?? true,
    };
  });
  const draft = {
    openPreview: vi.fn((sink: (payload: unknown) => void) => {
      sideEffects.push('preview');
      sink({
        agentVersionId: 'draft-1',
        previewAgentBasic: {} as never,
      });
    }),
  };
  const editor = {
    compile: vi.fn(async () => {
      sideEffects.push('compile');
    }),
    issues: { value: [] },
  };
  const api = useOrchestrationTrial({
    draft: draft as never,
    editor: editor as never,
    saveNow,
    t: (key) => key,
  });
  return { api, draft, editor, saveNow, sideEffects };
}

describe('编排试运行', () => {
  beforeEach(() => {
    Object.defineProperty(window, 'message', {
      configurable: true,
      value: { warning: vi.fn() },
    });
  });

  it('试运行保存经统一 saveNow 队列，并在响应后刷新载荷', async () => {
    const { api, draft, saveNow, sideEffects } = createHarness();

    await api.openTrial();

    expect(saveNow).toHaveBeenCalledWith(false);
    expect(sideEffects).toEqual(['compile', 'save', 'preview']);
    expect(api.sideTab.value).toBe('trial');
    expect(api.trialEverOpened.value).toBe(true);
    expect(api.trialPayload.value?.agentVersionId).toBe('draft-1');
    expect(api.trialReloadKey.value).toBe(1);
    expect(draft.openPreview).toHaveBeenCalledTimes(1);
  });

  it('统一保存失败时中止试运行并提示', async () => {
    const { api, draft, saveNow } = createHarness({ saveOk: false });

    await api.openTrial();

    expect(saveNow).toHaveBeenCalledWith(false);
    expect(draft.openPreview).not.toHaveBeenCalled();
    expect(window.message.warning).toHaveBeenCalledWith(
      'pages.ai.agent.orchestrationRemoveNeedSave',
    );
  });

  it('复位试运行状态时清空载荷与刷新键', async () => {
    const { api } = createHarness();
    await api.openTrial();
    api.handleTrialStreamChunk({
      done: false,
      phase: 'node_started',
      nodeId: 'llm_1',
    } as never);
    expect(api.trialNodeStates.value).toMatchObject({ llm_1: 'running' });

    api.resetTrial();

    expect(api.sideTab.value).toBe('props');
    expect(api.trialEverOpened.value).toBe(false);
    expect(api.trialPayload.value).toBeNull();
    expect(api.trialReloadKey.value).toBe(0);
    expect(api.trialNodeStates.value).toEqual({});
  });
});
