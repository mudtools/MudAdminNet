<script setup lang="ts">
import type {
  DesignerSaveBo,
  DesignerValidationIssue,
} from '@mud/contracts/workflow';
import type { FlowIssue } from '@mud/workflow/core';
import type { DescriptionsProps } from 'antdv-next';

import { computed, ref, watch, withDefaults } from 'vue';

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

const props = withDefaults(
  defineProps<{
    canPublish: boolean;
    canPublishForm: boolean;
    dirty: boolean;
    disabled: boolean;
    issues: FlowIssue[];
    /** 编辑态绑定不完整时载荷为 null（渲染期序列化容错，见 MimicDesigner.buildDesignerPayload） */
    payload: DesignerSaveBo | null;
    /** 载荷构建失败原因；非空时预检/发布不可用 */
    payloadError?: string;
  }>(),
  { payloadError: '' },
);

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
/** 上一次预检通过时的载荷快照键；用于区分「未预检」与「预检过期」 */
const lastValidatedKey = ref('');
const serverIssues = ref<FlowIssue[]>([]);
const actionError = ref('');
const payloadKey = computed(() =>
  props.payload ? JSON.stringify(props.payload) : '',
);
let validateSeq = 0;
const descriptionItems = computed<DescriptionsProps['items']>(() => {
  const payload = props.payload;
  if (!payload) return [];
  return [
    {
      key: 'definitionId',
      label: t('pages.workflow.mimic.releasePanel.definitionId'),
      content:
        payload.definition.id ||
        t('pages.workflow.mimic.releasePanel.generatedAfterSave'),
    },
    {
      key: 'revision',
      label: t('pages.workflow.mimic.releasePanel.revision'),
      content: payload.expectedRevision,
    },
    {
      key: 'binding',
      label: t('pages.workflow.mimic.releasePanel.binding'),
      content: formBindingSummary(payload.definition.formBinding),
    },
    {
      key: 'formVersionId',
      label: t('pages.workflow.mimic.releasePanel.formVersionId'),
      content:
        payload.form.formVersionId ||
        t('pages.workflow.mimic.releasePanel.publishServer'),
    },
    {
      key: 'formContentHash',
      label: t('pages.workflow.mimic.releasePanel.formHash'),
      content:
        payload.form.expectedFormContentHash ||
        t('pages.workflow.mimic.releasePanel.none'),
    },
  ];
});
const allIssues = computed(() => [...props.issues, ...serverIssues.value]);
const errors = computed(() =>
  allIssues.value.filter((issue) => issue.level === 'error'),
);
const warnings = computed(() =>
  allIssues.value.filter((issue) => issue.level === 'warning'),
);
/** 发布阻断级 warning：预检通过也必须拦住确认发布，避免提交后才被后端门禁拒绝 */
const blockingWarnings = computed(() =>
  allIssues.value.filter(
    (issue) => issue.level === 'warning' && issue.blocking === true,
  ),
);
const isValidated = computed(
  () =>
    validatedKey.value === payloadKey.value &&
    errors.value.length === 0 &&
    blockingWarnings.value.length === 0,
);
const canPublishNow = computed(
  () =>
    props.payload !== null &&
    props.canPublish &&
    !props.disabled &&
    !props.dirty &&
    !validating.value &&
    isValidated.value,
);
/** 预检过期：曾预检通过，但载荷此后又变化 */
const precheckStale = computed(
  () =>
    props.payload !== null &&
    validatedKey.value === '' &&
    lastValidatedKey.value !== '' &&
    lastValidatedKey.value !== payloadKey.value,
);
/** 未预检：从前往后还没有任何一次成功预检 */
const needPrecheck = computed(
  () => props.payload !== null && validatedKey.value === '',
);

watch(payloadKey, () => {
  // 载荷变化使在途预检结果失效，同时复位加载态避免按钮永久 loading
  validateSeq++;
  validating.value = false;
  // 曾预检通过而载荷又变化：保留旧键用于「预检过期」提示
  if (validatedKey.value !== '') {
    lastValidatedKey.value = validatedKey.value;
  }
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
    blocking: issue.blocking === true,
  };
}

async function validate() {
  const payload = props.payload;
  if (!payload) return;
  const checkKey = payloadKey.value;
  const seq = ++validateSeq;
  validating.value = true;
  actionError.value = '';
  serverIssues.value = [];
  try {
    const result = await validateDesignerDefinition(payload);
    if (seq !== validateSeq || checkKey !== payloadKey.value) return;
    serverIssues.value = result.issues.map(toFlowIssue);
    if (
      result.valid &&
      errors.value.length === 0 &&
      blockingWarnings.value.length === 0
    ) {
      validatedKey.value = checkKey;
      lastValidatedKey.value = checkKey;
    }
  } catch (error) {
    if (seq !== validateSeq || checkKey !== payloadKey.value) return;
    actionError.value =
      error instanceof Error
        ? error.message
        : t('pages.workflow.mimic.releasePanel.precheckFailed');
  } finally {
    if (seq === validateSeq) validating.value = false;
  }
}

async function publish() {
  const payload = props.payload;
  if (!payload || !canPublishNow.value) return;
  publishing.value = true;
  actionError.value = '';
  try {
    await workflowDefinitionPublish(String(payload.definition.id), {
      expectedRevision: payload.expectedRevision,
      expectedFormContentHash:
        payload.form.expectedFormContentHash || undefined,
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

/** 顶栏「发布」跳转后自动补一次预检（仅未预检或预检过期时触发） */
function autoValidate() {
  if (!props.payload || isValidated.value || validating.value) return;
  void validate();
}

defineExpose({ autoValidate });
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
        <Button
          :loading="validating"
          :disabled="disabled || !payload"
          @click="validate"
        >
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
      v-else-if="payload?.form.mode === 'online' && !canPublishForm"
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
      v-else-if="payloadError"
      type="error"
      show-icon
      :message="
        $t('pages.workflow.mimic.releasePanel.payloadInvalid', {
          error: payloadError,
        })
      "
    />
    <Alert
      v-else-if="precheckStale"
      type="warning"
      show-icon
      :message="$t('pages.workflow.mimic.releasePanel.stalePrecheck')"
    />
    <Alert
      v-else-if="needPrecheck"
      type="info"
      show-icon
      :message="$t('pages.workflow.mimic.releasePanel.needPrecheck')"
    />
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
      v-else-if="blockingWarnings.length > 0"
      type="warning"
      show-icon
      :message="
        $t('pages.workflow.mimic.releasePanel.blockingWarnings', {
          count: blockingWarnings.length,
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

    <Descriptions
      v-if="payload"
      :column="1"
      size="small"
      bordered
      :items="descriptionItems"
    />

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

    <div class="text-muted-foreground flex flex-col gap-1 text-xs">
      <p>{{ $t('pages.workflow.mimic.releasePanel.revisionHint') }}</p>
      <p>{{ $t('pages.workflow.mimic.releasePanel.footer') }}</p>
    </div>
  </div>
</template>
