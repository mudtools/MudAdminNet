import type { AiKnowledge } from '@/api/ai/knowledge/model';

import { onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue';

import { aiKnowledgeList } from '@/api/ai/knowledge';
import { useMudI18n } from '@mud/ui/locales';
import { message } from 'antdv-next';

type LibraryViewMode = 'card' | 'table';

/** 知识库卡片视图：与表格共用筛选条件，带请求令牌避免筛选/翻页/切换视图的过期响应回写 */
export function useLibraryCards() {
  const { t } = useMudI18n();
  const viewMode = ref<LibraryViewMode>('card');
  const cardRows = ref<AiKnowledge[]>([]);
  const cardLoading = ref(false);
  const cardError = ref(false);
  const cardPage = reactive({ pageNum: 1, pageSize: 20, total: 0 });
  /** 最近一次提交的筛选条件，卡片模式翻页时复用 */
  const currentValues = ref<Record<string, unknown>>({});
  /** 请求令牌：筛选/翻页/切换视图后丢弃过期响应，避免旧页覆盖新条件 */
  let cardRequestToken = 0;

  function buildCardQuery(
    values: Record<string, unknown>,
    pageNum: number,
    pageSize: number,
  ) {
    const keyword = String(values.keyword ?? '').trim();
    const name = String(values.name ?? '').trim();
    return {
      keyword: keyword || undefined,
      name: name || undefined,
      pageNum,
      pageSize,
      status: (values.status || undefined) as string | undefined,
    };
  }

  async function loadCards() {
    const token = ++cardRequestToken;
    cardLoading.value = true;
    cardError.value = false;
    try {
      const resp = await aiKnowledgeList(
        buildCardQuery(
          currentValues.value,
          cardPage.pageNum,
          cardPage.pageSize,
        ),
      );
      if (token !== cardRequestToken) {
        return;
      }
      cardRows.value = resp?.rows ?? [];
      cardPage.total = Number(resp?.total ?? 0);
      // 删除末页最后一条时回退一页，避免停在空页
      if (cardRows.value.length === 0 && cardPage.pageNum > 1) {
        cardPage.pageNum -= 1;
        await loadCards();
      }
    } catch {
      if (token !== cardRequestToken) {
        return;
      }
      cardError.value = true;
      cardRows.value = [];
      message.error(t('pages.ai.knowledge.listLoadFailed'));
    } finally {
      if (token === cardRequestToken) {
        cardLoading.value = false;
      }
    }
  }

  async function searchCards(values: Record<string, unknown>) {
    currentValues.value = values;
    cardPage.pageNum = 1;
    await loadCards();
  }

  async function resetCards() {
    currentValues.value = {};
    cardPage.pageNum = 1;
    await loadCards();
  }

  /** 视图切换：表格由 VxeGrid 重建后 autoLoad，卡片视图需主动按当前筛选拉取 */
  watch(viewMode, async (mode) => {
    if (mode === 'card') {
      await loadCards();
      return;
    }
    // 离开卡片视图即废弃在途请求，避免失败提示串到表格视图
    cardRequestToken += 1;
    cardLoading.value = false;
  });

  onMounted(() => {
    void loadCards();
  });

  onBeforeUnmount(() => {
    cardRequestToken += 1;
  });

  return {
    cardError,
    cardLoading,
    cardPage,
    cardRows,
    loadCards,
    resetCards,
    searchCards,
    viewMode,
  };
}
