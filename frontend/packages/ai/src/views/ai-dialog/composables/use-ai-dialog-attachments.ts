import type { AiChatAttachment, AiRuntimeInfo } from '@mud/contracts/ai';

import type { ComputedRef, Ref } from 'vue';

import type {
  AiDialogAttachments,
  AiDialogChat,
  AiDialogMessageList,
} from '../composable-types';
import type { AiDialogProps } from '../dialog-props';

import { ref } from 'vue';

import { resolveAttachmentKind, useSentAttachmentUrls } from '@mud/core/ai';
import { message } from 'antdv-next';

/**
 * 附件组合式函数：文件选择与视觉门控、同意弹窗、上传重试、发送门控与已发送 URL。
 * 输入附件状态机、聊天状态机、props 与 runtime 能力，输出壳模板所需的状态与动作。
 */
export function useAiDialogAttachments(
  attachments: AiDialogAttachments,
  chat: AiDialogChat,
  props: AiDialogProps,
  options: {
    attachmentEnabled: ComputedRef<boolean>;
    config: Ref<AiRuntimeInfo | undefined>;
    currentModelSupportsVision: ComputedRef<boolean>;
    draft: Ref<string>;
    messageListRef: { value: AiDialogMessageList | undefined };
    refreshQuota: () => void;
    refreshSessionsIfVisible: () => void;
  },
) {
  const consentOpen = ref(false);
  const consentSaving = ref(false);
  /** 等用户确认条款后再发送的内容（同意后自动续发） */
  const pendingSend = ref<null | {
    attachments: AiChatAttachment[];
    text: string;
  }>(null);

  /** 已发送附件的预览地址缓存：输入区清空后，消息气泡仍能显示本次上传的图片缩略图 */
  const sentAttachmentUrls = useSentAttachmentUrls();
  const pendingAttachments = attachments.items;
  const attachmentsUploading = attachments.uploading;

  /** 图片附件缩略图：本次页面内上传过的图片有本地 url，历史图片回退为文件标签 */
  function attachmentUrl(ossId: string) {
    return (
      sentAttachmentUrls.urlOf(ossId) ??
      pendingAttachments.value.find((item) => item.ossId === ossId)?.url
    );
  }

  /** 失败条目点击重试：只重传该文件，不触发"同意"流程（同意状态已在此前确认） */
  async function handleRetryAttachment(uid: string) {
    const ok = await attachments.retry(uid);
    if (!ok) {
      message.warning('附件重试失败，请稍后再试或移除后重选');
    }
  }

  /** 选择文件后逐个上传；图片在非视觉模型下直接拦下 */
  async function handleFilesPicked(files: File[]) {
    if (!options.attachmentEnabled.value) {
      return;
    }
    const maxFiles = options.config.value?.attachmentMaxFiles ?? 5;
    for (const file of files) {
      if (
        resolveAttachmentKind(file.name) === 'image' &&
        !options.currentModelSupportsVision.value
      ) {
        message.warning(
          '当前模型不支持图片输入，请切换支持视觉的模型或改传文档',
        );
        continue;
      }
      await attachments.add(file, maxFiles);
    }
  }

  /** 真正投递一轮：清空草稿与附件 → 发送 → 失败时还原输入 */
  async function deliver(text: string, attachmentList: AiChatAttachment[]) {
    options.draft.value = '';
    void options.messageListRef.value?.scrollToBottom();
    const delivered = await chat.send(text, attachmentList);
    if (!delivered) {
      // 限流 / AI 未启用：首字都没产出，把输入与附件还原，避免用户重选重传
      options.draft.value = text;
      return;
    }
    // 先缓存缩略图地址再清空输入区附件，保证气泡里的图片不会降级成文件标签
    sentAttachmentUrls.remember(pendingAttachments.value);
    attachments.clear();
    options.refreshSessionsIfVisible();
    void options.refreshQuota();
    void options.messageListRef.value?.scrollToBottom();
  }

  async function handleQuickSend(text: string) {
    if (chat.streaming.value || attachments.uploading.value || !text.trim()) {
      return;
    }
    options.draft.value = text;
    await handleSend();
  }

  async function handleSend() {
    if (attachments.uploading.value) {
      return;
    }
    const text = options.draft.value;
    // 运行中：交互运行走追加输入端点（下一模型步合并），Push 运行走纠偏端点
    if (chat.streaming.value) {
      if (!text.trim()) {
        return;
      }
      const applied = chat.chatRunActive.value
        ? await chat.appendInput(text)
        : await chat.preempt(text);
      if (applied) {
        options.draft.value = '';
      }
      return;
    }
    const attachmentList = attachments.toRequestAttachments();
    if (!text.trim() && attachmentList.length === 0) {
      return;
    }

    // 合规：首次带附件需显式同意"内容会发送给第三方模型"，同意后自动续发
    if (
      attachmentList.length > 0 &&
      options.config.value?.attachmentRequireConsent &&
      !options.config.value.attachmentConsented
    ) {
      pendingSend.value = { text, attachments: attachmentList };
      consentOpen.value = true;
      return;
    }

    await deliver(text, attachmentList);
  }

  async function handleConsentConfirm() {
    consentSaving.value = true;
    try {
      await props.platform.api.grantConsent();
      if (options.config.value) {
        options.config.value.attachmentConsented = true;
      }
      consentOpen.value = false;
      const pending = pendingSend.value;
      pendingSend.value = null;
      if (pending) {
        await deliver(pending.text, pending.attachments);
      }
    } catch (caught) {
      message.error(
        caught instanceof Error ? caught.message : '保存同意状态失败',
      );
    } finally {
      consentSaving.value = false;
    }
  }

  function handleConsentCancel() {
    consentOpen.value = false;
    pendingSend.value = null;
  }

  async function handleRevokeConsent() {
    try {
      await props.platform.api.revokeConsent();
      if (options.config.value) {
        options.config.value.attachmentConsented = false;
      }
      message.success('已撤回附件使用同意');
    } catch (caught) {
      message.error(caught instanceof Error ? caught.message : '撤回失败');
    }
  }

  return {
    attachmentUrl,
    attachmentsUploading,
    consentOpen,
    consentSaving,
    deliver,
    handleConsentCancel,
    handleConsentConfirm,
    handleFilesPicked,
    handleQuickSend,
    handleRetryAttachment,
    handleRevokeConsent,
    handleSend,
    pendingAttachments,
    removeAttachment: attachments.remove,
    sentAttachmentUrls,
  };
}
