import type {
  AiToolGrantDeltaItem,
  AiToolGrantDeltaResult,
} from '@/api/ai/tool/model';

import type { Ref } from 'vue';

import { applyAiToolGrantDeltas } from '@/api/ai/tool';

export interface SubmitRoleGrantSaveOptions {
  added: number;
  checkedKeys: Ref<Set<string>>;
  deltas: AiToolGrantDeltaItem[];
  emitSaved: (result: AiToolGrantDeltaResult) => void;
  initialKeys: Ref<Set<string>>;
  removed: number;
  saving: Ref<boolean>;
  t: (key: string, params?: Record<string, unknown>) => string;
}

/** 提交目标角色的授权增量并同步保存结果与提示 */
export async function submitRoleGrantSave(
  options: SubmitRoleGrantSaveOptions,
): Promise<void> {
  const { added, checkedKeys, deltas, initialKeys, removed, saving, t } =
    options;
  if (saving.value) {
    return;
  }
  saving.value = true;
  try {
    const result = await applyAiToolGrantDeltas(deltas);
    const summary: AiToolGrantDeltaResult = {
      addedCount: result?.addedCount ?? added,
      changedToolCount: result?.changedToolCount ?? deltas.length,
      removedCount: result?.removedCount ?? removed,
    };
    window.message.success(
      t('pages.ai.tool.roleMode.saved', {
        added: summary.addedCount,
        removed: summary.removedCount,
      }),
    );
    initialKeys.value = new Set(checkedKeys.value);
    options.emitSaved(summary);
  } catch (caught) {
    window.message.error(
      caught instanceof Error && caught.message
        ? caught.message
        : t('pages.ai.tool.roleMode.saveFailed'),
    );
  } finally {
    saving.value = false;
  }
}
