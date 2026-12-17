import type { FlowDocument } from '@mud/workflow/core';

import type { ComputedRef, Ref } from 'vue';

import {
  getHisListByKey,
  workflowDefinitionCopy,
} from '@/api/workflow/definition';
import { queryDefById } from '@/api/workflow/designer';
import { downloadByData } from '@/utils/file/download';
import {
  FlowParseError,
  parseDefinition,
  serializeDocument,
} from '@mud/workflow/core';

/** 雪花 ID 保持字符串精度；非数字历史标识退回自然顺序。 */
export function compareVersionIds(left: string, right: string): number {
  if (/^\d+$/.test(left) && /^\d+$/.test(right)) {
    const a = BigInt(left);
    const b = BigInt(right);
    return a < b ? 1 : a > b ? -1 : 0;
  }
  return left.localeCompare(right, undefined, { numeric: true });
}

export interface FlowVersionsDeps {
  currentId: ComputedRef<null | string | undefined>;
  diffBase: Ref<FlowDocument | null>;
  diffLabel: Ref<string>;
  diffTarget: Ref<FlowDocument | null>;
  document: Ref<FlowDocument>;
  emit: (event: 'openVersion', id: string) => void;
  notify: (message: string) => void;
  t: (key: string, args?: Record<string, unknown>) => string;
  versionCompareOpen: Ref<boolean>;
}

export function useFlowVersions(deps: FlowVersionsDeps) {
  const {
    currentId,
    diffBase,
    diffLabel,
    diffTarget,
    document,
    emit,
    notify,
    t,
    versionCompareOpen,
  } = deps;

  function downloadJson() {
    const json = JSON.stringify(serializeDocument(document.value), null, 2);
    downloadByData(
      new Blob([json], { type: 'application/json' }),
      `${document.value.flowName || 'flow'}.json`,
    );
  }

  async function handleVersionCompare(id: string) {
    try {
      const def = await queryDefById(id);
      diffBase.value = document.value;
      diffTarget.value = parseDefinition(def);
      diffLabel.value = def.version ? `V${def.version}` : `#${id}`;
      versionCompareOpen.value = true;
    } catch (error) {
      notify(
        error instanceof FlowParseError
          ? t('pages.workflow.mimic.designer.historyParseFailed', {
              message: error.message,
            })
          : t('pages.workflow.mimic.designer.historyLoadFailed'),
      );
    }
  }

  async function handleVersionCopy(id: string) {
    try {
      await workflowDefinitionCopy(id);
      const list = await getHisListByKey(document.value.flowCode);
      const candidates = list
        .filter((item) => String(item.id) !== String(currentId.value))
        .sort((a, b) => compareVersionIds(String(b.id), String(a.id)));
      const nextId = candidates[0]?.id ?? id;
      emit('openVersion', String(nextId));
    } catch {
      notify(t('pages.workflow.mimic.designer.copyVersionFailed'));
    }
  }

  return { downloadJson, handleVersionCompare, handleVersionCopy };
}
