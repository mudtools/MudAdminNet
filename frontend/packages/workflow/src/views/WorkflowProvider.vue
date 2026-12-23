<script setup lang="ts">
import type { I18n } from 'vue-i18n';

import type { WorkflowApiResolver, WorkflowTaskListKind } from './api.js';

import { provide } from 'vue';

import { workflowContextKey } from './context.js';

const props = defineProps<{
  api: WorkflowApiResolver;
  hasAccess?: (codes: string[]) => boolean;
  /** 宿主 i18n：注册进 form-create 独立应用，供运行期选择器控件使用。 */
  i18n?: I18n;
  namespace?: string;
  /** 在线表单发起页跳转；管理端不传。 */
  openOnlineStart?: (definitionId: string) => void;
  /** 任务列表跳转；管理端不传（共享包不得出现业务端路由）。 */
  openTaskList?: (kind: WorkflowTaskListKind) => void;
}>();

provide(workflowContextKey, {
  api: props.api,
  hasAccess: (codes) => props.hasAccess?.(codes) ?? false,
  i18n: props.i18n,
  namespace: props.namespace || 'workflow',
  openTaskList: props.openTaskList
    ? (kind: WorkflowTaskListKind) => props.openTaskList?.(kind)
    : undefined,
  openOnlineStart: props.openOnlineStart
    ? (definitionId: string) => props.openOnlineStart?.(definitionId)
    : undefined,
});
</script>

<template>
  <slot />
</template>
