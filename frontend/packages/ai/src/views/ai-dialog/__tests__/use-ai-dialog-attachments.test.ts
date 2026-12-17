import type { AiChatAttachment, AiRuntimeInfo } from '@mud/contracts/ai';

import type { AiDialogPlatform } from '../../types';
import type { AiDialogAttachments, AiDialogChat } from '../composable-types';
import type { AiDialogProps } from '../dialog-props';

import { computed, ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useAiDialogAttachments } from '../composables/use-ai-dialog-attachments';

const messageMock = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('antdv-next', () => ({ message: messageMock }));

function createChat() {
  return {
    send: vi.fn(async () => true),
    streaming: ref(false),
  };
}

function createAttachments() {
  return {
    add: vi.fn(async () => {}),
    clear: vi.fn(),
    items: ref([]),
    remove: vi.fn(),
    retry: vi.fn(async () => true),
    toRequestAttachments: vi.fn((): AiChatAttachment[] => []),
    uploading: ref(false),
  };
}

function createConfig(overrides: Partial<AiRuntimeInfo> = {}): AiRuntimeInfo {
  return {
    attachmentConsented: false,
    attachmentEnabled: true,
    attachmentMaxFiles: 5,
    attachmentRequireConsent: false,
    enabled: true,
    maxMessages: 20,
    models: [],
    sessionTtlMinutes: 30,
    tools: [],
    ...overrides,
  };
}

function createPlatform() {
  return {
    api: {
      generateDocument: vi.fn(),
      grantConsent: vi.fn(async () => {}),
      revokeConsent: vi.fn(async () => {}),
    },
    getAccessToken: () => null,
    getClientId: () => null,
    hasPermission: () => true,
    streamUrl: '',
  };
}

type PlatformFake = ReturnType<typeof createPlatform>;

function createProps(platform: PlatformFake): AiDialogProps {
  return {
    embedded: false,
    enableAgentPicker: true,
    initialAgentId: null,
    initialPrompt: null,
    knowledgeBaseId: null,
    lockAgent: false,
    platform: platform as unknown as AiDialogPlatform,
    previewAgentBasic: null,
    previewAgentVersionId: null,
    scopeName: '',
    showSessionSidebar: true,
  };
}

const sharedProps = createProps(createPlatform());

function mountComposable(
  chat: ReturnType<typeof createChat>,
  attachments: ReturnType<typeof createAttachments>,
  props: AiDialogProps,
  config: AiRuntimeInfo,
  options: { attachmentEnabled: boolean; supportsVision: boolean },
) {
  const draft = ref('');
  return {
    attachments,
    chat,
    composable: useAiDialogAttachments(
      attachments as unknown as AiDialogAttachments,
      chat as unknown as AiDialogChat,
      props,
      {
        attachmentEnabled: computed(() => options.attachmentEnabled),
        config: ref(config),
        currentModelSupportsVision: computed(() => options.supportsVision),
        draft,
        messageListRef: { value: undefined },
        refreshQuota: vi.fn(),
        refreshSessionsIfVisible: vi.fn(),
      },
    ),
    draft,
  };
}

describe('use-ai-dialog-attachments', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('非视觉模型下拦截图片选择，文档仍按上限逐个上传', async () => {
    const attachments = createAttachments();
    const { composable } = mountComposable(
      createChat(),
      attachments,
      sharedProps,
      createConfig({ attachmentMaxFiles: 3 }),
      { attachmentEnabled: true, supportsVision: false },
    );
    const image = new File(['img'], 'shot.png');
    const doc = new File(['txt'], 'note.txt');

    await composable.handleFilesPicked([image, doc]);

    expect(messageMock.warning).toHaveBeenCalledTimes(1);
    expect(attachments.add).toHaveBeenCalledTimes(1);
    expect(attachments.add).toHaveBeenCalledWith(doc, 3);
  });

  it('附件开关关闭时直接忽略文件选择', async () => {
    const attachments = createAttachments();
    const { composable } = mountComposable(
      createChat(),
      attachments,
      sharedProps,
      createConfig(),
      { attachmentEnabled: false, supportsVision: true },
    );
    await composable.handleFilesPicked([new File(['x'], 'a.txt')]);
    expect(attachments.add).not.toHaveBeenCalled();
  });

  it('首次带附件需显式同意：同意后自动续发并清空输入区', async () => {
    const attachment = {
      kind: 'text',
      name: 'note.txt',
      ossId: 'o1',
      url: 'https://example.com/note.txt',
    } as unknown as AiChatAttachment;
    const config = createConfig({
      attachmentConsented: false,
      attachmentRequireConsent: true,
    });
    const platform = createPlatform();
    const chat = createChat();
    const attachments = createAttachments();
    attachments.toRequestAttachments.mockReturnValue([attachment]);
    const draft = ref('带附件的问题');
    const composable = useAiDialogAttachments(
      attachments as unknown as AiDialogAttachments,
      chat as unknown as AiDialogChat,
      createProps(platform),
      {
        attachmentEnabled: computed(() => true),
        config: ref(config),
        currentModelSupportsVision: computed(() => true),
        draft,
        messageListRef: { value: undefined },
        refreshQuota: vi.fn(),
        refreshSessionsIfVisible: vi.fn(),
      },
    );

    await composable.handleSend();
    expect(composable.consentOpen.value).toBe(true);
    expect(chat.send).not.toHaveBeenCalled();

    await composable.handleConsentConfirm();
    expect(platform.api.grantConsent).toHaveBeenCalled();
    expect(config.attachmentConsented).toBe(true);
    expect(chat.send).toHaveBeenCalledWith('带附件的问题', [attachment]);
    expect(draft.value).toBe('');
    expect(attachments.clear).toHaveBeenCalled();
  });

  it('取消同意保留草稿，不发送', async () => {
    const config = createConfig({
      attachmentConsented: false,
      attachmentRequireConsent: true,
    });
    const chat = createChat();
    const attachments = createAttachments();
    attachments.toRequestAttachments.mockReturnValue([
      { kind: 'text', name: 'a.txt', ossId: 'o1' },
    ] as never);
    const draft = ref('保留我');
    const composable = useAiDialogAttachments(
      attachments as unknown as AiDialogAttachments,
      chat as unknown as AiDialogChat,
      sharedProps,
      {
        attachmentEnabled: computed(() => true),
        config: ref(config),
        currentModelSupportsVision: computed(() => true),
        draft,
        messageListRef: { value: undefined },
        refreshQuota: vi.fn(),
        refreshSessionsIfVisible: vi.fn(),
      },
    );

    await composable.handleSend();
    await composable.handleConsentCancel();

    expect(chat.send).not.toHaveBeenCalled();
    expect(draft.value).toBe('保留我');
  });

  it('发送失败时还原草稿；成功时缓存已发送 URL 并刷新会话与额度', async () => {
    const attachment = {
      kind: 'image',
      name: 'shot.png',
      ossId: 'o1',
      url: 'local-url',
    } as unknown as AiChatAttachment;
    const chat = createChat();
    chat.send.mockResolvedValueOnce(false);
    const attachments = createAttachments();
    attachments.toRequestAttachments.mockReturnValue([attachment]);
    const draft = ref('问题');
    const refreshQuota = vi.fn();
    const refreshSessionsIfVisible = vi.fn();

    const local = useAiDialogAttachments(
      attachments as unknown as AiDialogAttachments,
      chat as unknown as AiDialogChat,
      sharedProps,
      {
        attachmentEnabled: computed(() => true),
        config: ref(createConfig()),
        currentModelSupportsVision: computed(() => true),
        draft,
        messageListRef: { value: undefined },
        refreshQuota,
        refreshSessionsIfVisible,
      },
    );
    await local.handleSend();
    expect(draft.value).toBe('问题');
    expect(attachments.clear).not.toHaveBeenCalled();

    chat.send.mockResolvedValueOnce(true);
    attachments.items.value = [attachment] as never;
    await local.handleSend();
    expect(local.sentAttachmentUrls.urlOf('o1')).toBe('local-url');
    expect(refreshSessionsIfVisible).toHaveBeenCalled();
    expect(refreshQuota).toHaveBeenCalled();
    expect(attachments.clear).toHaveBeenCalled();
  });

  it('快捷发送门控：空文本与生成中不发送', async () => {
    const chat = createChat();
    const { composable } = mountComposable(
      chat,
      createAttachments(),
      sharedProps,
      createConfig(),
      { attachmentEnabled: true, supportsVision: true },
    );
    await composable.handleQuickSend('   ');
    expect(chat.send).not.toHaveBeenCalled();

    chat.streaming.value = true;
    await composable.handleQuickSend('你好');
    expect(chat.send).not.toHaveBeenCalled();
  });

  it('失败重试与撤销同意的提示分支', async () => {
    const platform = createPlatform();
    const attachments = createAttachments();
    const local = useAiDialogAttachments(
      attachments as unknown as AiDialogAttachments,
      createChat() as unknown as AiDialogChat,
      createProps(platform),
      {
        attachmentEnabled: computed(() => true),
        config: ref(createConfig()),
        currentModelSupportsVision: computed(() => true),
        draft: ref(''),
        messageListRef: { value: undefined },
        refreshQuota: vi.fn(),
        refreshSessionsIfVisible: vi.fn(),
      },
    );

    attachments.retry.mockResolvedValueOnce(false);
    await local.handleRetryAttachment('uid-1');
    expect(messageMock.warning).toHaveBeenCalled();

    await local.handleRevokeConsent();
    expect(platform.api.revokeConsent).toHaveBeenCalled();
    expect(messageMock.success).toHaveBeenCalled();

    platform.api.revokeConsent.mockRejectedValueOnce(new Error('revoke fail'));
    await local.handleRevokeConsent();
    expect(messageMock.error).toHaveBeenCalled();
  });
});
