import type { AiToolItem } from '@/api/ai/tool/model';

import type { Ref } from 'vue';

import type { ToolTranslator } from './tool-actions';

import { ref } from 'vue';

import { MAX_BATCH_TOOLS } from './tool-filter';

export interface ToolBatchOptions {
  allItems: Ref<AiToolItem[]>;
  clearSelectionAndCheckbox: () => void;
  isSelected: (key: number | string) => boolean;
  reconcileAfterSave: () => Promise<void>;
  t: ToolTranslator;
  toggleSelection: (key: number | string, checked: boolean) => void;
}

/** 工具列表批量授权弹窗的状态与提交流程 */
export function useToolBatch(options: ToolBatchOptions) {
  const { t } = options;
  const batchOpen = ref(false);
  const batchAction = ref<'add' | 'remove'>('add');
  const batchToolKeys = ref<string[]>([]);

  function selectedToolItems() {
    return options.allItems.value.filter((item) =>
      options.isSelected(item.toolKey),
    );
  }

  function openBatch(action: 'add' | 'remove') {
    const selected = selectedToolItems();
    const grantableSelected = selected.filter((item) => item.requiresGrant);
    const skipped = selected.length - grantableSelected.length;
    if (skipped > 0) {
      window.message.warning(
        t('pages.ai.tool.batch.skippedBuiltin', { count: skipped }),
      );
      for (const item of selected) {
        if (!item.requiresGrant) {
          options.toggleSelection(item.toolKey, false);
        }
      }
    }
    if (grantableSelected.length === 0) {
      return;
    }
    if (grantableSelected.length > MAX_BATCH_TOOLS) {
      window.message.warning(
        t('pages.ai.tool.batch.limitExceeded', {
          count: grantableSelected.length,
        }),
      );
      return;
    }
    batchAction.value = action;
    batchToolKeys.value = grantableSelected.map((item) => item.toolKey);
    batchOpen.value = true;
  }

  async function handleBatchSubmitted() {
    options.clearSelectionAndCheckbox();
    await options.reconcileAfterSave();
  }

  return {
    batchAction,
    batchOpen,
    batchToolKeys,
    handleBatchSubmitted,
    openBatch,
  };
}
