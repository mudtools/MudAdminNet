import type { AiDialogPlatform } from '@mud/ai/views';
import type { AiChatCitation } from '@mud/contracts/ai';

import { useRouter } from 'vue-router';

import { BIZ_API_BASE_URL } from '@/config';
import { $t } from '@/locales';
import { runtime } from '@/runtime';
import { useAccessStore } from '@/stores';
import { aiKnowledgeContentPath, createAiApi } from '@mud/core/ai';
import { Modal } from 'antdv-next';

/**
 * 业务端 AI 平台能力适配（docs/需求说明-05-AI.md）：
 * 共享视图 `@mud/ai/views` 只接收能力，不读取 home 单例；
 * 这里是 home 侧唯一的「平台差异翻译层」，AI 对话页与知识库内问答面板共用。
 *
 * 模型治理入口在业务端不可用，故不提供 `openModelConfig`（对应按钮自动隐藏）。
 */
export function useBizAiPlatform(): AiDialogPlatform {
  const accessStore = useAccessStore();
  const router = useRouter();
  const canReadKnowledge = () =>
    accessStore.accessCodes.includes('ai:knowledge:read');
  const canDownloadCitation = canReadKnowledge;

  /** 引用回跳知识库：定位到对应知识库与文档，形成「答案 → 原文」闭环 */
  function openCitationSource(citation: AiChatCitation) {
    void router.push({
      path: '/ai-knowledge',
      query: {
        documentId: String(citation.documentId),
        knowledgeId: String(citation.knowledgeId),
      },
    });
  }

  async function downloadCitation(citation: AiChatCitation) {
    const blob = await runtime.http.get<Blob>(
      aiKnowledgeContentPath(citation.knowledgeId, citation.documentId),
      { isTransformResponse: false, responseType: 'blob' },
    );
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download =
      citation.fileName || $t('pages.home.extra.ai.downloadFallback');
    link.click();
    URL.revokeObjectURL(url);
  }

  return {
    api: createAiApi(runtime.http),
    streamUrl: `${BIZ_API_BASE_URL}/ai/chat/stream`,
    getAccessToken: () => runtime.session.accessToken,
    getClientId: () => runtime.clientId,
    onUnauthorized: () => runtime.handleUnauthorized(),
    // 业务端与全局弹窗一致：统一样式、危险色与自定义按钮文案（PRD-08 §6.4）
    confirm: (options) =>
      new Promise<boolean>((resolve) => {
        Modal.confirm({
          centered: true,
          cancelText: options.cancelText ?? $t('pages.common.cancel'),
          content: options.content,
          okButtonProps: options.danger ? { danger: true } : undefined,
          okText: options.okText ?? $t('pages.common.confirm'),
          onCancel: () => resolve(false),
          onOk: () => resolve(true),
          title: options.title,
        });
      }),
    // 业务端不具备治理权限，但业务权限（如文档上传）按当前账号权限码判定
    hasPermission: (code) => accessStore.accessCodes.includes(code),
    canDownloadCitation,
    downloadCitation,
    // 生成文档后跳「我的文档」，形成保存 → 查看的闭环
    openDocumentCenter: () => void router.push('/document/mine'),
    // 无原文读取权限时只展示引用片段，不提供跳转定位（需求 06 FR-4 口径）
    ...(canReadKnowledge() ? { openCitationSource } : {}),
  };
}
