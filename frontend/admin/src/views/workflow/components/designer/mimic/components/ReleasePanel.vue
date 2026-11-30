<script setup lang="ts">
import type {
  DesignerSaveBo,
  DesignerValidationIssue,
} from '@mud/contracts/workflow';
import type { FlowIssue } from '@mud/workflow/core';
import type { DescriptionsProps } from 'antdv-next';

import { computed, ref, watch } from 'vue';

import { workflowDefinitionPublish } from '@/api/workflow/definition';
import { validateDesignerDefinition } from '@/api/workflow/designer';
import { formBindingSummary } from '@mud/workflow/core';
import {
  Alert,
  Button,
  Descriptions,
  message,
  Space,
  Spin,
  Tag,
} from 'antdv-next';

defineOptions({ name: 'ReleasePanel' });

const props = defineProps<{
  canPublish: boolean;
  canPublishForm: boolean;
  dirty: boolean;
  disabled: boolean;
  issues: FlowIssue[];
  payload: DesignerSaveBo;
}>();
const emit = defineEmits<{
  published: [];
  save: [];
}>();

const validating = ref(false);
const publishing = ref(false);
const validatedKey = ref('');
const serverIssues = ref<FlowIssue[]>([]);
const actionError = ref('');
const payloadKey = computed(() => JSON.stringify(props.payload));
const descriptionItems = computed<DescriptionsProps['items']>(() => [
  {
    key: 'definitionId',
    label: '定义 ID',
    content: props.payload.definition.id || '保存后生成',
  },
  {
    key: 'revision',
    label: '设计 revision',
    content: props.payload.expectedRevision,
  },
  {
    key: 'binding',
    label: '表单绑定',
    content: formBindingSummary(props.payload.definition.formBinding),
  },
  {
    key: 'formVersionId',
    label: '精确表单版本',
    content: props.payload.form.formVersionId || '发布时由服务端确定',
  },
  {
    key: 'formContentHash',
    label: '表单并发哈希',
    content: props.payload.form.expectedFormContentHash || '无',
  },
]);
const allIssues = computed(() => [...props.issues, ...serverIssues.value]);
const errors = computed(() =>
  allIssues.value.filter((issue) => issue.level === 'error'),
);
const warnings = computed(() =>
  allIssues.value.filter((issue) => issue.level === 'warning'),
);
const isValidated = computed(
  () => validatedKey.value === payloadKey.value && errors.value.length === 0,
);
const canPublishNow = computed(
  () =>
    props.canPublish &&
    !props.disabled &&
    !props.dirty &&
    !validating.value &&
    isValidated.value,
);

watch(payloadKey, () => {
  validatedKey.value = '';
  serverIssues.value = [];
  actionError.value = '';
});

function toFlowIssue(issue: DesignerValidationIssue): FlowIssue {
  return {
    level:
      issue.level === 'warning' || issue.level === 'info'
        ? issue.level
        : 'error',
    message: issue.message,
    stepId: issue.stepId ?? undefined,
    branchId: issue.branchId ?? undefined,
    field: issue.field ?? undefined,
  };
}

async function validate() {
  validating.value = true;
  actionError.value = '';
  serverIssues.value = [];
  try {
    const result = await validateDesignerDefinition(props.payload);
    serverIssues.value = result.issues.map(toFlowIssue);
    if (result.valid && errors.value.length === 0) {
      validatedKey.value = payloadKey.value;
    }
  } catch (error) {
    actionError.value =
      error instanceof Error ? error.message : '发布预检失败，请稍后重试';
  } finally {
    validating.value = false;
  }
}

async function publish() {
  if (!canPublishNow.value) return;
  publishing.value = true;
  actionError.value = '';
  try {
    await workflowDefinitionPublish(String(props.payload.definition.id), {
      expectedRevision: props.payload.expectedRevision,
      expectedFormContentHash:
        props.payload.form.expectedFormContentHash || undefined,
    });
    message.success('发布成功，流程已转为只读');
    emit('published');
  } catch (error) {
    actionError.value =
      error instanceof Error ? error.message : '发布失败，请稍后重试';
  } finally {
    publishing.value = false;
  }
}
</script>

<template>
  <div class="mx-auto flex w-full max-w-[880px] flex-col gap-4 px-4 py-6">
    <div class="flex flex-wrap items-center justify-between gap-3">
      <div>
        <h3 class="text-sm font-semibold">发布设置</h3>
        <p class="text-muted-foreground mt-1 text-xs">
          预检只读；确认后在同一事务内发布流程与在线表单草稿。
        </p>
      </div>
      <Space>
        <Button :loading="validating" :disabled="disabled" @click="validate">
          发布预检
        </Button>
        <Button v-if="dirty" @click="emit('save')">保存当前修改</Button>
        <Button
          type="primary"
          :loading="publishing"
          :disabled="!canPublishNow"
          @click="publish"
        >
          确认发布
        </Button>
      </Space>
    </div>

    <Alert
      v-if="!canPublish"
      type="warning"
      show-icon
      message="当前账号没有流程发布权限"
    />
    <Alert
      v-else-if="payload.form.mode === 'online' && !canPublishForm"
      type="warning"
      show-icon
      message="当前账号没有在线表单发布权限；若绑定工作草稿，发布会被服务端拒绝"
    />
    <Alert
      v-if="dirty"
      type="warning"
      show-icon
      message="存在未保存修改，请先保存再发布"
    />
    <Alert v-if="actionError" type="error" show-icon :message="actionError" />
    <Alert
      v-if="errors.length > 0"
      type="error"
      show-icon
      :message="`存在 ${errors.length} 个阻断发布的问题`"
    />
    <Alert
      v-else-if="warnings.length > 0"
      type="warning"
      show-icon
      :message="`${warnings.length} 条提醒，确认后可继续发布`"
    />
    <Alert
      v-else-if="isValidated"
      type="success"
      show-icon
      message="服务端预检通过，可以发布"
    />

    <Descriptions :column="1" size="small" bordered :items="descriptionItems" />

    <Spin :spinning="validating">
      <div v-if="allIssues.length > 0" class="flex flex-col gap-1">
        <div
          v-for="(issue, index) in allIssues"
          :key="`${issue.level}-${issue.stepId}-${issue.branchId}-${issue.field}-${index}`"
          class="border-border rounded border px-3 py-2 text-xs"
          :class="issue.level === 'error' ? 'text-red-600' : 'text-amber-600'"
        >
          <Tag :color="issue.level === 'error' ? 'error' : 'warning'">
            {{ issue.level === 'error' ? '错误' : '提醒' }}
          </Tag>
          {{ issue.message }}
        </div>
      </div>
    </Spin>

    <p class="text-muted-foreground text-xs">
      发布后流程不可原地编辑；修改需复制新版本。若设计或表单在预检后发生变化，必须重新预检。
    </p>
  </div>
</template>
