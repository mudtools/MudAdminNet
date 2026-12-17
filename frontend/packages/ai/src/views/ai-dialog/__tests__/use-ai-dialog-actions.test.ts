import type { AiChatCitation, AiToolActionResult } from '@mud/contracts/ai';

import type { AiConfirmOptions, AiDialogPlatform } from '../../types';
import type { AiDialogChat } from '../composable-types';
import type { AiDialogProps } from '../dialog-props';
import type { AiDialogSessionControls } from '../session-controls';

import { ref } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { useAiDialogActions } from '../composables/use-ai-dialog-actions';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

const messageMock = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
}));

vi.mock('antdv-next', () => ({ message: messageMock }));

function createChat() {
  return {
    cancelPendingAction: vi.fn(async () => {}),
    clear: vi.fn(async () => {}),
    confirmPendingAction: vi.fn(async () => null as AiToolActionResult | null),
    editResend: vi.fn(async () => {}),
    pendingAction: ref(null),
    regenerate: vi.fn(async () => {}),
  } as unknown as AiDialogChat;
}

function createSessionControls(): AiDialogSessionControls {
  return {
    invalidateSessionLoad: vi.fn(),
    refreshSessions: vi.fn(async () => {}),
    refreshSessionsIfVisible: vi.fn(),
  };
}

function createPlatform(
  confirm?: (options: AiConfirmOptions) => Promise<boolean>,
) {
  return {
    confirm,
    getAccessToken: () => null,
    getClientId: () => null,
    hasPermission: () => true,
    streamUrl: '',
  } as unknown as AiDialogPlatform;
}

function createProps(
  platform: AiDialogPlatform,
  overrides: Partial<AiDialogProps> = {},
): AiDialogProps {
  return {
    embedded: false,
    enableAgentPicker: true,
    initialAgentId: null,
    initialPrompt: null,
    knowledgeBaseId: null,
    lockAgent: false,
    platform,
    previewAgentBasic: null,
    previewAgentVersionId: null,
    scopeName: '',
    showSessionSidebar: true,
    ...overrides,
  };
}

describe('use-ai-dialog-actions', () => {
  const originalConfirm = globalThis.confirm;

  beforeEach(() => {
    vi.clearAllMocks();
    globalThis.confirm = vi.fn(() => true);
  });

  afterEach(() => {
    globalThis.confirm = originalConfirm;
  });

  it('平台未注入确认时回落浏览器 confirm，注入时优先使用平台弹窗', async () => {
    const fallback = useAiDialogActions(
      createChat(),
      createProps(createPlatform()),
      createSessionControls(),
    );
    await expect(
      fallback.confirmPlatform({ content: '内容', title: '标题' }),
    ).resolves.toBe(true);
    expect(globalThis.confirm).toHaveBeenCalledWith('标题\n\n内容');

    const seen: string[] = [];
    const platformConfirm = vi.fn(async (options: AiConfirmOptions) => {
      seen.push(options.title);
      return false;
    });
    const injected = useAiDialogActions(
      createChat(),
      createProps(createPlatform(platformConfirm)),
      createSessionControls(),
    );
    await expect(
      injected.confirmPlatform({ content: '', title: '平台' }),
    ).resolves.toBe(false);
    expect(seen).toEqual(['平台']);
    expect(globalThis.confirm).toHaveBeenCalledTimes(1);
  });

  it('清空对话：有侧栏文案提示改用新会话，危险色且刷新列表', async () => {
    const chat = createChat();
    const sessionControls = createSessionControls();
    const props = createProps(createPlatform());
    const actions = useAiDialogActions(chat, props, sessionControls);

    await actions.handleClear();

    expect(chat.clear).toHaveBeenCalled();
    expect(sessionControls.invalidateSessionLoad).toHaveBeenCalled();
    expect(sessionControls.refreshSessions).toHaveBeenCalled();

    globalThis.confirm = vi.fn(() => false);
    await actions.handleClear();
    expect(chat.clear).toHaveBeenCalledTimes(1);
  });

  it('无侧栏时清空文案不引导新会话', async () => {
    const confirm = vi.fn(async (_options: AiConfirmOptions) => true);
    const props = createProps(createPlatform(confirm), {
      showSessionSidebar: false,
    });
    const actions = useAiDialogActions(
      createChat(),
      props,
      createSessionControls(),
    );

    await actions.handleClear();

    expect(confirm).toHaveBeenCalledWith(
      expect.objectContaining({ danger: true, okText: '清空' }),
    );
    const options = must(confirm.mock.calls[0])[0];
    expect(options.content).not.toContain('新会话');
  });

  it('重新生成与编辑重发都会刷新可见会话', async () => {
    const chat = createChat();
    const sessionControls = createSessionControls();
    const actions = useAiDialogActions(
      chat,
      createProps(createPlatform()),
      sessionControls,
    );

    await actions.handleRegenerate();
    expect(chat.regenerate).toHaveBeenCalled();

    await actions.handleEditResend('m1', '改写后的问题');
    expect(chat.editResend).toHaveBeenCalledWith('m1', '改写后的问题');

    expect(sessionControls.refreshSessionsIfVisible).toHaveBeenCalledTimes(2);
  });

  it('提案确认按类型给提示：文档带单号、其他用服务端文案、失败与异常分流', async () => {
    const chat = createChat();
    chat.pendingAction.value = { actionKind: 'document' } as never;
    const actions = useAiDialogActions(
      chat,
      createProps(createPlatform()),
      createSessionControls(),
    );

    vi.mocked(chat.confirmPendingAction).mockResolvedValueOnce({
      billCode: 'doc-9',
      message: '',
      success: true,
    });
    await actions.handleConfirmPendingAction();
    expect(messageMock.success).toHaveBeenCalledWith('已生成文档（ID：doc-9）');

    chat.pendingAction.value = {
      actionKind: 'scheduling_add_job',
    } as never;
    vi.mocked(chat.confirmPendingAction).mockResolvedValueOnce({
      message: '已写入表格',
      success: true,
    });
    await actions.handleConfirmPendingAction();
    expect(messageMock.success).toHaveBeenCalledWith('已写入表格');

    vi.mocked(chat.confirmPendingAction).mockResolvedValueOnce({
      message: '服务端拒绝',
      success: false,
    });
    await actions.handleConfirmPendingAction();
    expect(messageMock.error).toHaveBeenCalledWith('服务端拒绝');

    vi.mocked(chat.confirmPendingAction).mockResolvedValueOnce(null);
    await actions.handleConfirmPendingAction();
    expect(messageMock.success).toHaveBeenCalledTimes(2);

    vi.mocked(chat.confirmPendingAction).mockRejectedValueOnce(
      new Error('network'),
    );
    await actions.handleConfirmPendingAction();
    expect(messageMock.error).toHaveBeenCalledWith('network');
  });

  it('取消提案失败时提示', async () => {
    const chat = createChat();
    const actions = useAiDialogActions(
      chat,
      createProps(createPlatform()),
      createSessionControls(),
    );

    await actions.handleCancelPendingAction();
    expect(chat.cancelPendingAction).toHaveBeenCalled();

    vi.mocked(chat.cancelPendingAction).mockRejectedValueOnce(
      new Error('cancel fail'),
    );
    await actions.handleCancelPendingAction();
    expect(messageMock.error).toHaveBeenCalledWith('cancel fail');
  });

  it('引用打开与来源跳转', () => {
    const citation = {
      documentId: 'd1',
      documentName: '知识文档',
      knowledgeBaseId: 'kb1',
    } as unknown as AiChatCitation;
    const openCitationSource = vi.fn();
    const platform = createPlatform();
    (platform as { openCitationSource?: unknown }).openCitationSource =
      openCitationSource;
    const actions = useAiDialogActions(
      createChat(),
      createProps(platform),
      createSessionControls(),
    );

    actions.handleOpenCitation(citation);
    expect(actions.citationOpen.value).toBe(true);
    expect(actions.activeCitation.value).toEqual(citation);

    actions.openCitationSource(citation);
    expect(openCitationSource).toHaveBeenCalledWith(citation);
  });
});
