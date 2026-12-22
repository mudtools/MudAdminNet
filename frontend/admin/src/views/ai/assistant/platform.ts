import type { AiDialogPlatform } from '@mud/ai/views';
import type { AiChatCitation } from '@mud/contracts/ai';

import { defineComponent, h, ref } from 'vue';
import { useRouter } from 'vue-router';

import { aiKnowledgeDownload } from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { appConfig } from '@/hooks/app-config';
import { runtime } from '@/runtime';
import { useAccessStore } from '@/stores';
import { downloadFileFromBlob } from '@/utils/download';
import { findProviderMeta } from '@/views/ai/model/provider-presets';
import { createAiApi } from '@mud/core/ai';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { Checkbox } from 'antdv-next';

/**
 * 管理端平台能力适配（docs/需求说明-05-AI.md）：
 * 共享视图 `@mud/ai/views` 只接收能力，不读取 admin 单例；
 * 这里是 admin 侧唯一的"平台差异翻译层"。
 */
export function useAdminAiPlatform(): AiDialogPlatform {
  const { t } = useI18n() as unknown as {
    t: (key: string, params?: Record<string, unknown>) => string;
  };
  const { apiURL, clientId } = appConfig;
  const accessStore = useAccessStore();
  const router = useRouter();
  const { hasAccessByCodes } = useAccess();

  return {
    api: createAiApi(runtime.http),
    streamUrl: `${apiURL}/ai/chat/stream`,
    getAccessToken: () => accessStore.accessToken ?? null,
    getClientId: () => clientId ?? null,
    // 「我的额度」提示：跟随当前模型，0 = 不限的维度不展示
    formatQuotaHint: (quota) => {
      const parts: string[] = [];
      if (quota.callLimit > 0) {
        parts.push(
          t('pages.ai-quota.myQuotaCallsLeft', { count: quota.remainingCalls }),
        );
      }
      if (quota.tokenLimit > 0) {
        parts.push(
          t('pages.ai-quota.myQuotaTokensLeft', {
            count: quota.remainingTokens,
          }),
        );
      }
      return parts.length > 0
        ? parts.join(' · ')
        : t('pages.ai-quota.myQuotaUnlimited');
    },
    // 采样覆盖是调试能力：仅管理端开放（PRD-23 G3）
    debugSampling: true,
    onUnauthorized: () => runtime.handleUnauthorized(),
    // 管理端保留原有的阻塞式确认弹窗；共享视图只拿到 Promise<boolean>
    confirm: (options) =>
      new Promise<boolean>((resolve) => {
        window.modal.confirm({
          cancelText: options.cancelText ?? t('pages.common.cancel'),
          content: options.content,
          okText: options.okText ?? t('pages.common.confirm'),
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
        window.modal.confirm({
          cancelText: options.cancelText ?? t('pages.common.cancel'),
          content: h(Content),
          okText: options.okText ?? t('pages.common.confirm'),
          onCancel: () => resolve({ checked: checked.value, confirmed: false }),
          onOk: () => resolve({ checked: checked.value, confirmed: true }),
          title: options.title,
        });
      }),
    hasPermission: (code) => hasAccessByCodes([code]),
    canDownloadCitation: () => hasAccessByCodes(['ai:knowledge:read']),
    openModelConfig: () => void router.push('/ai/model'),
    openAgentConfig: () => void router.push('/ai/agent'),
    openDocumentCenter: () => void router.push('/document/list'),
    downloadCitation: async (citation) => {
      const blob = await aiKnowledgeDownload(
        citation.knowledgeId,
        citation.documentId,
      );
      downloadFileFromBlob({ fileName: citation.fileName, source: blob });
    },
    // 原文二进制读取：供对话引用详情内嵌查看器预览；无 read 权限不注入
    ...(hasAccessByCodes(['ai:knowledge:read'])
      ? {
          loadCitationBlob: async (citation: AiChatCitation) =>
            aiKnowledgeDownload(citation.knowledgeId, citation.documentId),
        }
      : {}),
    // 模型下拉的供应商品牌图标：复用模型配置页的厂商图标，未知供应商回退通用图标
    renderModelIcon: (provider) =>
      h(IconifyIcon, {
        class: 'size-4 shrink-0',
        icon: findProviderMeta(provider ?? undefined)?.icon ?? 'lucide:box',
      }),
  };
}
