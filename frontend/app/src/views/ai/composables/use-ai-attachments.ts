import type { AiChatAttachment, AiRuntimeInfo } from '@mud/contracts/ai';
import type {
  AiApi,
  AiPendingAttachment,
  useSentAttachmentUrls,
} from '@mud/core/ai';

import type { Ref } from 'vue';

import { Dialog, showImagePreview, showToast } from '@/adapters/mobile-ui';
import { errorMessage } from '@/utils/errors';

/** 允许选择的附件类型（服务端仍按扩展名/大小二次校验） */
export const ACCEPT_TYPES =
  'image/png,image/jpeg,image/webp,image/gif,.txt,.md,.csv,.json,.log,.docx,.xlsx,.pdf';

/** 附件状态机视图契约：只声明本组合式函数用到的能力 */
export interface AiAttachmentsState {
  add: (file: File, maxFiles: number) => Promise<boolean>;
  clear: () => void;
  items: Ref<AiPendingAttachment[]>;
  ready: Ref<AiPendingAttachment[]>;
  remove: (uid: string) => void;
  retry: (uid: string) => void;
  toRequestAttachments: () => AiChatAttachment[];
  uploading: Ref<boolean>;
}

type SentAttachmentUrlsState = ReturnType<typeof useSentAttachmentUrls>;

/** 运行时中与附件相关的配置（由 runtime 组合式函数透出，避免重复读取配置） */
export interface AiAttachmentsRuntimeConfig {
  config: Ref<AiRuntimeInfo | undefined>;
  maxFiles: Ref<number>;
  supportsVision: Ref<boolean>;
}

export interface AiAttachmentsDeps {
  network: { online: boolean };
  runtimeConfig?: AiAttachmentsRuntimeConfig;
}

/**
 * AI 对话附件：选择、上传、发送前合规同意、预览与已发送地址缓存。
 *
 * 同意沿用现有 `Dialog.confirm` 内联确认 + `api.grantConsent`，不引入弹窗组件；
 * 文件选择由 Composer 持有隐藏 input，这里只处理选中的文件。
 */
export function useAiAttachments(
  attachments: AiAttachmentsState,
  sentAttachmentUrls: SentAttachmentUrlsState,
  api: AiApi,
  deps: AiAttachmentsDeps,
) {
  const attachmentItems = attachments.items;
  const uploading = attachments.uploading;
  const ready = attachments.ready;

  /** 离线时所有会发请求的动作都先拦下，避免「转圈后失败」 */
  function ensureOnline() {
    if (deps.network.online) {
      return true;
    }
    showToast({ message: '网络已断开，请恢复连接后重试', type: 'fail' });
    return false;
  }

  /**
   * 首次带附件发送前的合规同意：同意状态写服务端并与 PC/业务端共用，
   * 任一端确认后其它端不再重复询问。
   */
  async function ensureAttachmentConsent(): Promise<boolean> {
    const config = deps.runtimeConfig?.config.value;
    if (!config?.attachmentRequireConsent || config.attachmentConsented) {
      return true;
    }
    try {
      await Dialog.confirm({
        confirmButtonText: '同意并继续',
        message:
          '你选择的附件内容会随本轮提问发送给第三方模型服务商，用于生成回答。\n请勿上传包含密钥、身份证号、客户隐私等敏感信息的文件。',
        title: '发送附件前请确认',
      });
    } catch {
      return false;
    }
    try {
      await api.grantConsent();
      if (config) {
        config.attachmentConsented = true;
      }
      return true;
    } catch (caught) {
      showToast({
        message: errorMessage(caught, deps.network.online),
        type: 'fail',
      });
      return false;
    }
  }

  /** 原生文件选择后的统一入口：视觉门控、数量限制与失败提示都保留原文案 */
  async function handleFilesPicked(files: File[]) {
    if (!ensureOnline()) {
      return;
    }
    const supportsVision = deps.runtimeConfig?.supportsVision.value === true;
    const maxFiles = deps.runtimeConfig?.maxFiles.value ?? 5;
    for (const file of files) {
      if (file.type.startsWith('image/') && !supportsVision) {
        showToast('当前模型不支持图片输入，请改传文档');
        continue;
      }
      const added = await attachments.add(file, maxFiles);
      if (!added) {
        const failed = attachments.items.value.at(-1);
        showToast(failed?.error ?? '附件未添加');
      }
    }
  }

  function attachmentLabel(item: AiPendingAttachment) {
    if (item.status === 'uploading') {
      return item.progress > 0 ? `${item.progress}%` : '上传中…';
    }
    return item.name;
  }

  function attachmentUrl(ossId: string) {
    return sentAttachmentUrls.urlOf(ossId);
  }

  function previewAttachment(file: AiChatAttachment) {
    const url = attachmentUrl(file.ossId);
    if (!url) {
      return;
    }
    showImagePreview({ images: [url], startPosition: 0 });
  }

  /** 发送成功后缓存缩略图地址，再清空输入区，保证气泡里的图片不降级成文件标签 */
  function rememberSent() {
    sentAttachmentUrls.remember(attachmentItems.value);
  }

  return {
    ACCEPT_TYPES,
    attachmentItems,
    uploading,
    ready,
    ensureAttachmentConsent,
    handleFilesPicked,
    attachmentLabel,
    attachmentUrl,
    previewAttachment,
    rememberSent,
    retry: attachments.retry,
    remove: attachments.remove,
    clear: attachments.clear,
    toRequestAttachments: attachments.toRequestAttachments,
  };
}
