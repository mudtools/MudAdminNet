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

// 使用 getter 读取 props：宿主替换 api/回调后，消费方读取上下文时能追踪最新值
provide(workflowContextKey, {
  get api() {
    return props.api;
  },
  hasAccess: (codes) => props.hasAccess?.(codes) ?? false,
  get i18n() {
    return props.i18n;
  },
  get namespace() {
    return props.namespace || 'workflow';
  },
  get openTaskList() {
    return props.openTaskList
      ? (kind: WorkflowTaskListKind) => props.openTaskList?.(kind)
      : undefined;
  },
  get openOnlineStart() {
    return props.openOnlineStart
      ? (definitionId: string) => props.openOnlineStart?.(definitionId)
      : undefined;
  },
});
</script>

<template>
  <slot />
</template>
