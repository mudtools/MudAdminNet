import type { AiKnowledgeWorkspace } from '@/api/ai/knowledge/model';

import type { Ref } from 'vue';

import { computed } from 'vue';

import { useAccess } from '@/components/access';
import { useI18n } from '@mud/ui/locales';

/** 权限与库启停派生：入口显隐、禁用原因都在这里，壳与表格只消费 */
export function useDocumentPermissions(knowledge: Ref<AiKnowledgeWorkspace>) {
  const { t } = useI18n() as unknown as {
    t: (key: string, params?: Record<string, unknown>) => string;
  };
  const { hasAccessByCodes } = useAccess();

  /** 知识库启停：停用后上传/导入由后端拒绝，前端同步禁用入口 */
  const knowledgeEnabled = computed(() => knowledge.value.status === '0');

  const canUpload = computed(
    () =>
      hasAccessByCodes(['ai:knowledge:document:upload']) &&
      knowledge.value.canEditDocuments,
  );
  const canRead = computed(
    () => hasAccessByCodes(['ai:knowledge:read']) && knowledge.value.canRead,
  );
  const canReprocess = computed(
    () =>
      hasAccessByCodes(['ai:knowledge:document:reprocess']) &&
      knowledge.value.canEditDocuments,
  );
  const canRemoveDocument = computed(
    () =>
      hasAccessByCodes(['ai:knowledge:document:remove']) &&
      knowledge.value.canEditDocuments,
  );
  const canExportDocuments = computed(() =>
    hasAccessByCodes(['ai:knowledge:document:list']),
  );

  /**
   * 文档中心导入入口：`hasAccessByCodes` 是「任一命中」语义，因此三个权限码必须分别判断再取与，
   * 否则只有 `document:list` 的用户也会看到可点按钮，点开提交才 403。
   * 权限口径：加文档到库 + 读文档列表 + 批量导入端点 + 目标库编辑位 + 库启用。
   */
  const canImportFromCenter = computed(
    () =>
      knowledgeEnabled.value &&
      knowledge.value.canEditDocuments &&
      hasAccessByCodes(['ai:knowledge:document:upload']) &&
      hasAccessByCodes(['document:list']) &&
      hasAccessByCodes(['document:document:edit']),
  );

  const importDisabledReason = computed(() => {
    if (!knowledgeEnabled.value) {
      return t('pages.ai.knowledge.knowledgeDisabledTip');
    }
    if (canImportFromCenter.value) {
      return '';
    }
    return t('pages.ai.knowledge.importNoPermission');
  });

  return {
    canExportDocuments,
    canImportFromCenter,
    canRead,
    canRemoveDocument,
    canReprocess,
    canUpload,
    importDisabledReason,
    knowledgeEnabled,
  };
}

export type DocumentPermissions = ReturnType<typeof useDocumentPermissions>;
