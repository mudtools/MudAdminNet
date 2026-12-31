<script setup lang="ts">
import type { AiAutoTask, AiAutoTaskOptions } from '@mud/contracts/ai';

import type { AutoTaskFormField } from './auto-task-validation';

import { computed, nextTick, ref, watch } from 'vue';

import {
  aiAutoTaskCreate,
  aiAutoTaskOptions,
  aiAutoTaskUpdate,
} from '@/api/ai/auto-task';
import { useVbenModal } from '@/components';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Form,
  FormItem,
  Input,
  message,
  Select,
  TextArea,
} from 'antdv-next';

import { AUTO_TASK_MESSAGE_NS as NS } from './auto-task';
import AutoTaskAdvancedFields from './auto-task-advanced-fields.vue';
import { autoTaskErrorMessage, mapAutoTaskError } from './auto-task-errors';
import {
  autoTaskFormFromRecord,
  buildAutoTaskFormSummary,
  createEmptyAutoTaskForm,
  toAutoTaskBo,
} from './auto-task-form';
import AutoTaskRecipientField from './auto-task-recipient-field.vue';
import AutoTaskScheduleField from './auto-task-schedule-field.vue';
import {
  formatAutoTaskErrors,
  validateAutoTaskForm,
} from './auto-task-validation';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const editing = ref<AiAutoTask | null>(null);
const options = ref<AiAutoTaskOptions | null>(null);
const optionsLoading = ref(false);
const optionsFailed = ref(false);
const formData = ref(createEmptyAutoTaskForm());
const fieldErrors = ref<Partial<Record<AutoTaskFormField, string>>>({});
const recipientLabels = ref<Record<string, string>>({});
const submitting = ref<'draft' | 'enable' | null>(null);
const scheduleFieldRef = ref<InstanceType<typeof AutoTaskScheduleField>>();

const limits = computed(() => options.value?.limits ?? null);
const title = computed(() =>
  editing.value ? t(`${NS}.form.titleEdit`) : t(`${NS}.form.titleCreate`),
);
const enableAllowed = computed(() => options.value?.automationEnabled === true);

const [BasicModal, modalApi] = useVbenModal({
  width: 720,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData<{ record?: AiAutoTask | null }>() ?? {};
    editing.value = data.record ?? null;
    void openForm(editing.value);
    return null;
  },
  onClosed() {
    editing.value = null;
    options.value = null;
    fieldErrors.value = {};
    recipientLabels.value = {};
    submitting.value = null;
    formData.value = createEmptyAutoTaskForm();
  },
});

watch(
  formData,
  () => {
    if (Object.keys(fieldErrors.value).length > 0) {
      fieldErrors.value = {};
    }
  },
  { deep: true },
);

watch(
  () => formData.value.runIdentity,
  (identity) => {
    if (identity === 'system' && formData.value.writeToolWhitelist.length > 0) {
      formData.value.writeToolWhitelist = [];
    }
  },
);

const agentChoices = computed(() => {
  const choices = (options.value?.agents ?? []).map((agent) => ({
    label: agent.name,
    value: agent.id,
  }));
  const record = editing.value;
  if (
    record?.agentId &&
    !choices.some((item) => item.value === record.agentId)
  ) {
    choices.push({
      label: t(`${NS}.form.agentUnavailableOption`, {
        name: record.agentName || record.agentId,
      }),
      value: record.agentId,
    });
  }
  return choices;
});

const agentUnavailable = computed(() => {
  const record = editing.value;
  const loaded = options.value;
  if (!record?.agentId || !loaded) {
    return false;
  }
  return (
    formData.value.agentId === record.agentId &&
    (record.agentAvailable === false ||
      !loaded.agents.some((agent) => agent.id === record.agentId))
  );
});

const summaryText = computed(() => {
  const model = formData.value;
  const agent =
    options.value?.agents.find((item) => item.id === model.agentId)?.name ??
    editing.value?.agentName ??
    '';
  return buildAutoTaskFormSummary(model, agent, recipientLabels.value, t);
});

async function openForm(record: AiAutoTask | null) {
  optionsLoading.value = true;
  optionsFailed.value = false;
  let loaded: AiAutoTaskOptions | null = null;
  try {
    loaded = await aiAutoTaskOptions();
    options.value = loaded;
  } catch (caught) {
    optionsFailed.value = true;
    options.value = null;
    message.error(autoTaskErrorMessage(caught, t(`${NS}.optionsLoadFailed`)));
  } finally {
    optionsLoading.value = false;
  }
  fieldErrors.value = {};
  const currentUser = loaded?.currentUser;
  recipientLabels.value = currentUser?.id
    ? { [currentUser.id]: currentUser.name }
    : {};
  formData.value = record
    ? autoTaskFormFromRecord(record)
    : createEmptyAutoTaskForm(currentUser?.id);
  void nextTick(() => scheduleFieldRef.value?.refreshPreview());
}

function statusOf(field: AutoTaskFormField): '' | 'error' {
  return fieldErrors.value[field] ? 'error' : '';
}

function helpOf(field: AutoTaskFormField): string | undefined {
  return fieldErrors.value[field];
}

function handleRecipientLabels(labels: Record<string, string>) {
  recipientLabels.value = { ...recipientLabels.value, ...labels };
}

async function handleSubmit(paused: boolean) {
  if (submitting.value) {
    return;
  }
  const current = options.value;
  if (!current) {
    message.error(t(`${NS}.form.optionsUnavailable`));
    return;
  }
  const errors = validateAutoTaskForm(formData.value, current);
  fieldErrors.value = formatAutoTaskErrors(errors, t);
  if (errors.length > 0) {
    return;
  }
  if (!paused && !current.automationEnabled) {
    message.error(t(`${NS}.errors.automationDisabled`));
    return;
  }
  submitting.value = paused ? 'draft' : 'enable';
  modalApi.lock(true);
  try {
    const payload = toAutoTaskBo(formData.value, paused);
    const jobId = editing.value?.jobId;
    if (jobId) {
      await aiAutoTaskUpdate(jobId, payload);
      message.success(t(`${NS}.form.updateSuccess`));
    } else {
      await aiAutoTaskCreate(payload);
      message.success(t(`${NS}.form.createSuccess`));
    }
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    const text = autoTaskErrorMessage(caught, t(`${NS}.form.saveFailed`));
    const mapping = mapAutoTaskError(text);
    if (mapping.messageKey) {
      const friendly = t(mapping.messageKey);
      if (mapping.field) {
        fieldErrors.value = { ...fieldErrors.value, [mapping.field]: friendly };
      } else {
        message.error(friendly);
      }
    } else {
      message.error(text);
    }
  } finally {
    submitting.value = null;
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :loading="optionsLoading" :title="title">
    <Alert
      v-if="optionsFailed"
      class="mb-3"
      show-icon
      :message="$t('pages.ai.agentRun.autoTask.optionsLoadFailed')"
      type="warning"
    />
    <Alert
      v-else-if="options && !options.automationEnabled"
      class="mb-3"
      show-icon
      :message="$t('pages.ai.agentRun.autoTask.form.automationDisabled')"
      type="info"
    />
    <Form :label-col="FORM_LABEL_COL" :model="formData" layout="vertical">
      <FormItem
        :help="helpOf('jobName')"
        :label="$t('pages.ai.agentRun.autoTask.form.jobName')"
        :validate-status="statusOf('jobName')"
        required
      >
        <Input
          v-model:value="formData.jobName"
          allow-clear
          :maxlength="limits?.jobNameMaxChars"
          :placeholder="
            $t('pages.ai.agentRun.autoTask.form.jobNamePlaceholder')
          "
        />
      </FormItem>

      <FormItem
        :help="helpOf('agentId')"
        :label="$t('pages.ai.agentRun.autoTask.form.agent')"
        :validate-status="statusOf('agentId')"
        required
      >
        <Select
          v-model:value="formData.agentId"
          allow-clear
          class="w-full"
          :options="agentChoices"
          option-filter-prop="label"
          :placeholder="$t('pages.ai.agentRun.autoTask.form.agentPlaceholder')"
          show-search
        />
        <div v-if="agentUnavailable" class="text-muted-foreground mt-1 text-xs">
          {{ $t('pages.ai.agentRun.autoTask.form.agentUnavailableHint') }}
        </div>
      </FormItem>

      <FormItem
        :help="helpOf('taskPrompt')"
        :label="$t('pages.ai.agentRun.autoTask.form.prompt')"
        :validate-status="statusOf('taskPrompt')"
        required
      >
        <TextArea
          v-model:value="formData.taskPrompt"
          allow-clear
          :maxlength="limits?.taskPromptMaxChars"
          :placeholder="$t('pages.ai.agentRun.autoTask.form.promptPlaceholder')"
          :rows="4"
        />
        <div class="text-muted-foreground mt-1 text-right text-xs">
          {{
            $t('pages.ai.agentRun.autoTask.form.promptCount', {
              count: formData.taskPrompt.length,
              max: limits?.taskPromptMaxChars ?? 0,
            })
          }}
        </div>
      </FormItem>

      <FormItem
        :help="helpOf('schedule')"
        :label="$t('pages.ai.agentRun.autoTask.form.schedule')"
        :validate-status="statusOf('schedule')"
        required
      >
        <AutoTaskScheduleField
          ref="scheduleFieldRef"
          v-model:custom-cron="formData.customCron"
          v-model:day-of-month="formData.dayOfMonth"
          v-model:schedule-kind="formData.scheduleKind"
          v-model:time="formData.time"
          v-model:week-day="formData.weekDay"
        />
      </FormItem>

      <FormItem
        :help="
          helpOf('recipientUserIds') ??
          $t('pages.ai.agentRun.autoTask.form.recipientHelp')
        "
        :label="$t('pages.ai.agentRun.autoTask.form.recipient')"
        :validate-status="statusOf('recipientUserIds')"
      >
        <AutoTaskRecipientField
          v-model="formData.recipientUserIds"
          :current-user="options?.currentUser ?? null"
          @labels-change="handleRecipientLabels"
        />
      </FormItem>

      <AutoTaskAdvancedFields
        v-model:budget-tokens="formData.budgetTokens"
        v-model:description="formData.description"
        v-model:max-turns="formData.maxTurns"
        v-model:retry-on-failure="formData.retryOnFailure"
        v-model:run-identity="formData.runIdentity"
        v-model:timeout-seconds="formData.timeoutSeconds"
        v-model:write-tool-whitelist="formData.writeToolWhitelist"
        :errors="fieldErrors"
        :limits="limits"
        :write-tools="options?.writeTools ?? []"
      />

      <div
        class="border-border bg-muted/40 mt-3 rounded-md border px-3 py-2 text-sm"
      >
        {{ summaryText }}
      </div>
    </Form>

    <template #footer>
      <Button :disabled="submitting !== null" @click="modalApi.close()">
        {{ $t('common.cancel') }}
      </Button>
      <Button
        :disabled="submitting !== null"
        :loading="submitting === 'draft'"
        @click="handleSubmit(true)"
      >
        {{ $t('pages.ai.agentRun.autoTask.form.saveDraft') }}
      </Button>
      <Button
        :disabled="submitting !== null || !enableAllowed"
        :loading="submitting === 'enable'"
        type="primary"
        @click="handleSubmit(false)"
      >
        {{ $t('pages.ai.agentRun.autoTask.form.saveEnable') }}
      </Button>
    </template>
  </BasicModal>
</template>
