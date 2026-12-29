import type { Ref } from 'vue';

import { computed } from 'vue';

import { extText } from '@mud/workflow/core';

/** 子流程扩展字段读写：统一空值兜底与写入裁剪 */
export function useSubProcessFields(
  ext: Ref<Record<string, unknown>>,
  patchExt: (code: string, value: string) => void,
) {
  function field(code: string, fallback = '') {
    return computed({
      get: () => extText(ext.value, code) || fallback,
      set: (value: string) => patchExt(code, value.trim()),
    });
  }

  return {
    subProcessCode: field('SubProcessCode'),
    subProcessVersionPolicy: field('SubProcessVersionPolicy', 'latest'),
    subProcessVersion: field('SubProcessVersion'),
    subProcessInput: field('SubProcessInput'),
    subProcessOutput: field('SubProcessOutput'),
  };
}
