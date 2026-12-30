import type { AiDialogPlatform } from '@mud/ai/views';
import type { AiChatCitation } from '@mud/contracts/ai';

import { defineComponent, h, ref } from 'vue';
import { useRouter } from 'vue-router';

import { BIZ_API_BASE_URL } from '@/config';
import { $t } from '@/locales';
import { runtime } from '@/runtime';
import { useAccessStore } from '@/stores';
import { aiKnowledgeContentPath, createAiApi } from '@mud/core/ai';
import { saveBlobFile } from '@mud/documents/preview';
import { Checkbox, Modal } from 'antdv-next';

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
    if (!canReadKnowledge()) {
      return;
    }
    void router.push({
      path: '/ai-knowledge',
      query: {
        documentId: String(citation.documentId),
        knowledgeId: String(citation.knowledgeId),
      },
    });
  }

  /** 读取原文二进制：下载与对话引用内嵌查看器共用同一条链路 */
  async function loadCitationBlob(citation: AiChatCitation) {
    // 权限变更后按调用时最新权限码判定，避免使用装配期快照
    if (!canReadKnowledge()) {
      throw new Error($t('pages.home.extra.ai.noKnowledgeReadPermission'));
    }
    return runtime.http.get<Blob>(
      aiKnowledgeContentPath(citation.knowledgeId, citation.documentId),
      { isTransformResponse: false, responseType: 'blob' },
    );
  }

  async function downloadCitation(citation: AiChatCitation) {
    const blob = await loadCitationBlob(citation);
    saveBlobFile(
      blob,
      citation.fileName || $t('pages.home.extra.ai.downloadFallback'),
    );
  }

  return {
    api: createAiApi(runtime.http),
    streamUrl: `${BIZ_API_BASE_URL}/ai/chat/stream`,
    getAccessToken: () => runtime.session.accessToken,
    getClientId: () => runtime.clientId,
    // 「我的额度」提示：跟随当前模型，0 = 不限的维度不展示
    formatQuotaHint: (quota) => {
      const parts: string[] = [];
      if (quota.callLimit > 0) {
        parts.push(
          $t('pages.ai-quota.myQuotaCallsLeft', {
            count: quota.remainingCalls,
          }),
        );
      }
      if (quota.tokenLimit > 0) {
        parts.push(
          $t('pages.ai-quota.myQuotaTokensLeft', {
            count: quota.remainingTokens,
          }),
        );
      }
      return parts.length > 0
        ? parts.join(' · ')
        : $t('pages.ai-quota.myQuotaUnlimited');
    },
    onUnauthorized: () => runtime.handleUnauthorized(),
    // 业务端与全局弹窗一致：统一样式、危险色与自定义按钮文案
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
    // 覆盖确认需要「本次会话不再提示」复选框：在确认内容里追加受控 Checkbox
    confirmWithCheckbox: (options) =>
      new Promise<{ checked: boolean; confirmed: boolean }>((resolve) => {
        const checked = ref(options.checkboxDefault ?? false);
        // 复选框需随交互回显，用独立渲染函数持有 checked 依赖（静态 VNode 不会重渲染）
        const Content = defineComponent({
          setup: () => () =>
            h('div', { class: 'flex flex-col gap-2' }, [
              h('div', options.content),
              h(
                Checkbox,
                {
                  checked: checked.value,
                  'onUpdate:checked': (value: boolean) => {
                    checked.value = value;
                  },
                },
                () => options.checkboxLabel,
              ),
            ]),
        });
        Modal.confirm({
          centered: true,
          cancelText: options.cancelText ?? $t('pages.common.cancel'),
          content: h(Content),
          okButtonProps: options.danger ? { danger: true } : undefined,
          okText: options.okText ?? $t('pages.common.confirm'),
          onCancel: () => resolve({ checked: checked.value, confirmed: false }),
          onOk: () => resolve({ checked: checked.value, confirmed: true }),
          title: options.title,
        });
      }),
    // 业务端不具备治理权限，但业务权限（如文档上传）按当前账号权限码判定
    hasPermission: (code) => accessStore.accessCodes.includes(code),
    canDownloadCitation,
    downloadCitation,
    // 生成文档后跳「我的文档」，形成保存 → 查看的闭环
    openDocumentCenter: () => void router.push('/document/mine'),
    loadCitationBlob,
    openCitationSource,
  };
}
