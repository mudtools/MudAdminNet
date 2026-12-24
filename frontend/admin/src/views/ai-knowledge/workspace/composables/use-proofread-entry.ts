import type { ID } from '@/api/common';

import { reactive, ref } from 'vue';

/**
 * OCR 人工校对抽屉入口状态：文档行「校对」按钮与低置信徽章共用打开动作，
 * 校对完成/弃稿/恢复机器文本后统一刷新列表与摘要计数。
 */
export function useProofreadEntry(onChanged: () => void, refresh: () => void) {
  const documentId = ref<ID | null>(null);
  const fileName = ref('');
  const initialPage = ref<number>();
  const open = ref(false);

  function openProofread(
    document: { fileName: string; id: ID },
    page?: number,
  ) {
    documentId.value = document.id;
    fileName.value = document.fileName;
    initialPage.value = page;
    open.value = true;
  }

  function handleChanged() {
    refresh();
    onChanged();
  }

  // reactive 包裹：模板与上下文消费时 ref 属性自动解包，无需 .value
  return reactive({
    documentId,
    fileName,
    handleChanged,
    initialPage,
    open,
    openProofread,
  });
}
