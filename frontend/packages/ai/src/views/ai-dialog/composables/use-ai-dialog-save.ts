import type { AiChatBubble } from '@mud/core/ai';

import type { Ref } from 'vue';

import type { AiDialogPlatform, AiDocumentSavePayload } from '../../types';

import { computed, h, ref } from 'vue';

import { deriveDocumentTitle } from '@mud/core/ai';
import { message } from 'antdv-next';

/**
 * 保存为文档组合式函数：权限门禁、弹窗状态与提交首尾。
 * 输入平台能力与消息列表，输出壳模板所需的状态与动作。
 */
export function useAiDialogSave(
  platform: AiDialogPlatform,
  messages: Ref<AiChatBubble[]>,
) {
  /** 「保存为文档」需要文档上传权限（与后端端点同一权限码） */
  const canSaveDocument = computed(() =>
    platform.hasPermission('document:document:upload'),
  );

  /**
   * 保存为文档（受控生成）：模型只产出内容，写入由用户在对话框中确认后触发；
   * 后端沿用上传权限与扩展名白名单，生成结果为草稿。
   */
  const saveDialogOpen = ref(false);
  const saveDialogBusy = ref(false);
  const saveDialogTitle = ref('');
  const saveDialogMarkdown = ref('');

  function handleSaveAsDocument(id: string) {
    const bubble = messages.value.find((item) => item.id === id);
    if (!bubble?.content?.trim()) {
      return;
    }
    saveDialogTitle.value = deriveDocumentTitle(bubble.content);
    saveDialogMarkdown.value = bubble.content;
    saveDialogOpen.value = true;
  }

  async function handleConfirmSaveDocument(payload: AiDocumentSavePayload) {
    if (saveDialogBusy.value) {
      return;
    }
    saveDialogBusy.value = true;
    try {
      const isExcel = payload.format === 'xlsx';
      const documentId = await platform.api.generateDocument({
        title: payload.title,
        format: payload.format,
        markdown: isExcel ? undefined : saveDialogMarkdown.value,
        tables: isExcel ? payload.tables : undefined,
        categoryId: 0,
        tagIds: [],
      });
      saveDialogOpen.value = false;
      const openDocumentCenter = platform.openDocumentCenter;
      message.success(
        openDocumentCenter
          ? {
              content: h('span', [
                `已保存为文档（ID：${documentId}）`,
                h(
                  'a',
                  {
                    class: 'ml-2',
                    onClick: () => openDocumentCenter(),
                  },
                  '打开文档中心',
                ),
              ]),
            }
          : `已保存为文档（ID：${documentId}）`,
      );
    } catch (caught) {
      message.error(
        caught instanceof Error ? caught.message : '保存为文档失败',
      );
    } finally {
      saveDialogBusy.value = false;
    }
  }

  return {
    canSaveDocument,
    handleConfirmSaveDocument,
    handleSaveAsDocument,
    saveDialogBusy,
    saveDialogMarkdown,
    saveDialogOpen,
    saveDialogTitle,
  };
}
