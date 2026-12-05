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
import { useI18n } from '@mud/ui/locales';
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

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const validating = ref(false);
const publishing = ref(false);
const validatedKey = ref('');
const serverIssues = ref<FlowIssue[]>([]);
const actionError = ref('');
const payloadKey = computed(() => JSON.stringify(props.payload));
const descriptionItems = computed<DescriptionsProps['items']>(() => [
  {
    key: 'definitionId',
    label: t('pages.workflow.mimic.releasePanel.definitionId'),
    content:
      props.payload.definition.id ||
      t('pages.workflow.mimic.releasePanel.generatedAfterSave'),
  },
  {
    key: 'revision',
    label: t('pages.workflow.mimic.releasePanel.revision'),
    content: props.payload.expectedRevision,
  },
  {
    key: 'binding',
    label: t('pages.workflow.mimic.releasePanel.binding'),
    content: formBindingSummary(props.payload.definition.formBinding),
  },
  {
    key: 'formVersionId',
    label: t('pages.workflow.mimic.releasePanel.formVersionId'),
    content:
      props.payload.form.formVersionId ||
      t('pages.workflow.mimic.releasePanel.publishServer'),
  },
  {
    key: 'formContentHash',
    label: t('pages.workflow.mimic.releasePanel.formHash'),
    content:
      props.payload.form.expectedFormContentHash ||
      t('pages.workflow.mimic.releasePanel.none'),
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
      error instanceof Error
        ? error.message
        : t('pages.workflow.mimic.releasePanel.precheckFailed');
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
    message.success(t('pages.workflow.mimic.releasePanel.publishSuccess'));
    emit('published');
  } catch (error) {
    actionError.value =
      error instanceof Error
        ? error.message
        : t('pages.workflow.mimic.releasePanel.publishFailed');
  } finally {
    publishing.value = false;
  }
}
</script>

<template>
  <div class="mx-auto flex w-full max-w-[880px] flex-col gap-4 px-4 py-6">
    <div class="flex flex-wrap items-center justify-between gap-3">
      <div>
        <h3 class="text-sm font-semibold">
          {{ $t('pages.workflow.mimic.releasePanel.title') }}
        </h3>
        <p class="text-muted-foreground mt-1 text-xs">
          {{ $t('pages.workflow.mimic.releasePanel.desc') }}
        </p>
      </div>
      <Space>
        <Button :loading="validating" :disabled="disabled" @click="validate">
          {{ $t('pages.workflow.mimic.releasePanel.precheck') }}
        </Button>
        <Button v-if="dirty" @click="emit('save')">{{
          $t('pages.workflow.mimic.releasePanel.saveCurrent')
        }}</Button>
        <Button
          type="primary"
          :loading="publishing"
          :disabled="!canPublishNow"
          @click="publish"
        >
          {{ $t('pages.workflow.mimic.releasePanel.confirmPublish') }}
        </Button>
      </Space>
    </div>

    <Alert
      v-if="!canPublish"
      type="warning"
      show-icon
      :message="$t('pages.workflow.mimic.releasePanel.noPublishPermission')"
    />
    <Alert
      v-else-if="payload.form.mode === 'online' && !canPublishForm"
      type="warning"
      show-icon
      :message="$t('pages.workflow.mimic.releasePanel.noFormPublishPermission')"
    />
    <Alert
      v-if="dirty"
      type="warning"
      show-icon
      :message="$t('pages.workflow.mimic.releasePanel.dirty')"
    />
    <Alert v-if="actionError" type="error" show-icon :message="actionError" />
    <Alert
      v-if="errors.length > 0"
      type="error"
      show-icon
      :message="
        $t('pages.workflow.mimic.releasePanel.blocked', {
          count: errors.length,
        })
      "
    />
    <Alert
      v-else-if="warnings.length > 0"
      type="warning"
      show-icon
      :message="
        $t('pages.workflow.mimic.releasePanel.warnings', {
          count: warnings.length,
        })
      "
    />
    <Alert
      v-else-if="isValidated"
      type="success"
      show-icon
      :message="$t('pages.workflow.mimic.releasePanel.passed')"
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
            {{
              issue.level === 'error'
                ? $t('pages.workflow.mimic.releasePanel.error')
                : $t('pages.workflow.mimic.releasePanel.warning')
            }}
          </Tag>
          {{ issue.message }}
        </div>
      </div>
    </Spin>

    <p class="text-muted-foreground text-xs">
      {{ $t('pages.workflow.mimic.releasePanel.footer') }}
    </p>
  </div>
</template>
