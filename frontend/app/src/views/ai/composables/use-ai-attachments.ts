import type { AiChatAttachment, AiRuntimeInfo } from '@mud/contracts/ai';
import type {
  AiApi,
  AiPendingAttachment,
  useSentAttachmentUrls,
} from '@mud/core/ai';

import type { Ref } from 'vue';

import { Dialog, showImagePreview, showToast } from '@/adapters/mobile-ui';
import { $t as t } from '@/locales';
import { errorMessage } from '@/utils/errors';

import { ensureOnline } from './ensure-online';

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
        confirmButtonText: t('pages.app.ai.attachments.consentButton'),
        message: t('pages.app.ai.attachments.consentMessage'),
        title: t('pages.app.ai.attachments.consentTitle'),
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
    if (!ensureOnline(deps.network)) {
      return;
    }
    const supportsVision = deps.runtimeConfig?.supportsVision.value === true;
    const maxFiles = deps.runtimeConfig?.maxFiles.value ?? 5;
    for (const file of files) {
      if (file.type.startsWith('image/') && !supportsVision) {
        showToast(t('pages.app.ai.attachments.visionUnsupported'));
        continue;
      }
      const added = await attachments.add(file, maxFiles);
      if (!added) {
        const failed = attachments.items.value.at(-1);
        showToast(failed?.error ?? t('pages.app.ai.attachments.notAdded'));
      }
    }
  }

  function attachmentLabel(item: AiPendingAttachment) {
    if (item.status === 'uploading') {
      return item.progress > 0
        ? `${item.progress}%`
        : t('pages.app.ai.attachments.uploading');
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
