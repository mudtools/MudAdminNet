import type { AiKnowledgeVectorDelete } from '@/api/ai/knowledge/model';

import { reactive, ref } from 'vue';

import {
  aiKnowledgeOpsVectorDeletes,
  aiKnowledgeResetVectorDelete,
} from '@/api/ai/knowledge';
import { useI18n } from '@mud/ui/locales';
import { message, Modal } from 'antdv-next';

const DefaultPageSize = 20;

type Translate = (key: string, params?: Record<string, unknown>) => string;

export interface DeadLetterQueueDeps {
  hasReprocessAccess: boolean;
  /** 重置后同步顶部计数 */
  refreshSummary: () => Promise<void> | void;
}

/** 向量删除死信队列：独立查询条件与分页，重置复用单库端点 */
export function useDeadLetterQueue(deps: DeadLetterQueueDeps) {
  const { t } = useI18n() as unknown as { t: Translate };
  const { hasReprocessAccess, refreshSummary } = deps;

  const deadLoading = ref(false);
  const deadRows = ref<AiKnowledgeVectorDelete[]>([]);
  /** 死信查询条件：同样由标准搜索表单提交驱动。 */
  const deadQuery = reactive({
    keyword: '',
    knowledgeId: undefined as number | undefined,
  });
  const deadPager = reactive({
    pageNum: 1,
    pageSize: DefaultPageSize,
    total: 0,
  });

  async function loadDeadLetters() {
    deadLoading.value = true;
    try {
      const result = await aiKnowledgeOpsVectorDeletes({
        keyword: deadQuery.keyword?.trim() || undefined,
        knowledgeId: deadQuery.knowledgeId,
        pageNum: deadPager.pageNum,
        pageSize: deadPager.pageSize,
      });
      deadRows.value = result.rows ?? [];
      deadPager.total = Number(result.total ?? 0);
    } catch (caught) {
      message.error(
        caught instanceof Error
          ? caught.message
          : t('pages.ai.knowledge.opsDocsLoadFailed'),
      );
    } finally {
      deadLoading.value = false;
    }
  }

  /** 死信搜索提交与清空，语义同文档队列。 */
  function handleDeadLetterSearch(values: Record<string, unknown>) {
    Object.assign(deadQuery, values);
    // 同文档队列：关键词清空会提交 undefined，这里归一化为空串
    deadQuery.keyword =
      typeof values.keyword === 'string' ? values.keyword : '';
    deadPager.pageNum = 1;
    void loadDeadLetters();
  }

  function handleDeadLetterReset() {
    Object.assign(deadQuery, {
      keyword: '',
      knowledgeId: undefined,
    });
    deadPager.pageNum = 1;
    void loadDeadLetters();
  }

  function handleDeadTableChange(pagination: {
    current?: number;
    pageSize?: number;
  }) {
    const pageNum = pagination.current ?? deadPager.pageNum;
    const pageSize = pagination.pageSize ?? deadPager.pageSize;
    if (pageNum === deadPager.pageNum && pageSize === deadPager.pageSize) {
      return;
    }
    deadPager.pageNum = pageNum;
    deadPager.pageSize = pageSize;
    void loadDeadLetters();
  }

  function confirmResetDeadLetter(row: AiKnowledgeVectorDelete) {
    if (!hasReprocessAccess || !row.canReset) {
      return;
    }
    Modal.confirm({
      content: t('pages.ai.knowledge.resetDeadLetterConfirm'),
      okText: t('pages.ai.knowledge.confirmModify'),
      title: t('pages.ai.knowledge.resetDeadLetterAction'),
      onOk: async () => {
        try {
          await aiKnowledgeResetVectorDelete(
            String(row.knowledgeId),
            String(row.id),
          );
          message.success(t('pages.ai.knowledge.resetDeadLetterSuccess'));
          await Promise.all([loadDeadLetters(), refreshSummary()]);
        } catch (caught) {
          message.error(
            caught instanceof Error
              ? caught.message
              : t('pages.ai.knowledge.opsResetFailed'),
          );
        }
      },
    });
  }

  return {
    confirmResetDeadLetter,
    deadLoading,
    deadPager,
    deadQuery,
    deadRows,
    handleDeadLetterReset,
    handleDeadLetterSearch,
    handleDeadTableChange,
    loadDeadLetters,
  };
}

export type DeadLetterQueue = ReturnType<typeof useDeadLetterQueue>;
