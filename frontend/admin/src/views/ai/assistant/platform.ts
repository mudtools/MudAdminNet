import type { AiDialogPlatform } from '@mud/ai/views';

import { useRouter } from 'vue-router';

import { aiKnowledgeDownload } from '@/api/ai/knowledge';
import { useAccess } from '@/components/access';
import { usePreferences } from '@/core/preferences';
import { useAppConfig } from '@/hooks/use-app-config';
import { runtime } from '@/runtime';
import { useAccessStore } from '@/stores';
import { downloadFileFromBlob } from '@/utils/download';
import { createAiApi } from '@mud/core/ai';

/**
 * 管理端平台能力适配（docs/ai-dialog-multiclient-enhancement-plan.md §4.7）：
 * 共享视图 `@mud/ai/views` 只接收能力，不读取 admin 单例；
 * 这里是 admin 侧唯一的"平台差异翻译层"。
 */
export function useAdminAiPlatform(): AiDialogPlatform {
  const { apiURL, clientId } = useAppConfig(
    import.meta.env,
    import.meta.env.PROD,
  );
  const accessStore = useAccessStore();
  const router = useRouter();
  const { hasAccessByCodes } = useAccess();
  const { isDark } = usePreferences();

  return {
    api: createAiApi(runtime.http),
    streamUrl: `${apiURL}/ai/chat/stream`,
    getAccessToken: () => accessStore.accessToken ?? null,
    getClientId: () => clientId ?? null,
    onUnauthorized: () => runtime.handleUnauthorized(),
    // 管理端保留原有的阻塞式确认弹窗；共享视图只拿到 Promise<boolean>
    confirm: (options) =>
      new Promise<boolean>((resolve) => {
        window.modal.confirm({
          cancelText: options.cancelText ?? '取消',
          content: options.content,
          okText: options.okText ?? '确定',
          onCancel: () => resolve(false),
          onOk: () => resolve(true),
          title: options.title,
        });
      }),
    hasPermission: (code) => hasAccessByCodes([code]),
    canDownloadCitation: () => hasAccessByCodes(['ai:knowledge:read']),
    openModelConfig: () => void router.push('/ai/model'),
    downloadCitation: async (citation) => {
      const blob = await aiKnowledgeDownload(
        citation.knowledgeId,
        citation.documentId,
      );
      downloadFileFromBlob({ fileName: citation.fileName, source: blob });
    },
    isDark: () => isDark.value,
  };
}
