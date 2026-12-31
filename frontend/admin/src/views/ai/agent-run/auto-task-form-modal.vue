<script setup lang="ts">
import type {
  AiAutoTask,
  AiAutoTaskOptions,
  AiAutoTaskScheduleKind,
  AiAutoTaskSchedulePreview,
} from '@mud/contracts/ai';

import type { AutoTaskFormError, AutoTaskFormField } from './auto-task';

import { computed, ref, watch } from 'vue';

import {
  aiAutoTaskCreate,
  aiAutoTaskOptions,
  aiAutoTaskPreview,
  aiAutoTaskUpdate,
} from '@/api/ai/auto-task';
import { useVbenModal } from '@/components';
import { FORM_LABEL_COL, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  Collapse,
  CollapsePanel,
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
  Select,
  Switch,
  TextArea,
} from 'antdv-next';

import {
  AUTO_TASK_CRON_MAX,
  autoTaskErrorMessage,
  autoTaskFormFromRecord,
  buildAutoTaskSchedule,
  buildAutoTaskSummary,
  createEmptyAutoTaskForm,
  formatSchedule,
  mapAutoTaskError,
  AUTO_TASK_MESSAGE_NS as NS,
  toAutoTaskBo,
  validateAutoTaskForm,
  weekdayLabel,
} from './auto-task';
import AutoTaskRecipientField from './auto-task-recipient-field.vue';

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
const preview = ref<AiAutoTaskSchedulePreview | null>(null);
const previewLoading = ref(false);
const previewError = ref('');
const recipientLabels = ref<Record<string, string>>({});
const submitting = ref<'draft' | 'enable' | null>(null);

let previewTimer: ReturnType<typeof setTimeout> | undefined;
let previewSeq = 0;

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
    clearPreviewTimer();
    previewSeq += 1;
    editing.value = null;
    options.value = null;
    fieldErrors.value = {};
    preview.value = null;
    previewError.value = '';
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

const scheduleKindChoices = computed<
  { label: string; value: AiAutoTaskScheduleKind }[]
>(() => [
  { label: t(`${NS}.form.kindDaily`), value: 'daily' },
  { label: t(`${NS}.form.kindWeekly`), value: 'weekly' },
  { label: t(`${NS}.form.kindMonthly`), value: 'monthly' },
  { label: t(`${NS}.form.kindCustom`), value: 'custom' },
  { label: t(`${NS}.form.kindManual`), value: 'manual' },
]);

const weekdayChoices = computed(() =>
  [1, 2, 3, 4, 5, 6, 7].map((day) => ({
    label: weekdayLabel(day, t),
    value: day,
  })),
);

const pad = (value: number) => String(value).padStart(2, '0');
const hourChoices = Array.from({ length: 24 }, (_, hour) => ({
  label: pad(hour),
  value: pad(hour),
}));
const minuteChoices = Array.from({ length: 60 }, (_, minute) => ({
  label: pad(minute),
  value: pad(minute),
}));

const hourValue = computed({
  get: () => formData.value.time.slice(0, 2),
  set: (value: string) => {
    formData.value.time = `${value}:${formData.value.time.slice(3, 5) || '00'}`;
  },
});
const minuteValue = computed({
  get: () => formData.value.time.slice(3, 5) || '00',
  set: (value: string) => {
    formData.value.time = `${formData.value.time.slice(0, 2) || '00'}:${value}`;
  },
});

const identityChoices = computed(() => [
  { label: t(`${NS}.form.identityCreator`), value: 'creator' },
  { label: t(`${NS}.form.identitySystem`), value: 'system' },
]);

const writeToolChoices = computed(() => {
  const choices = (options.value?.writeTools ?? []).map((tool) => ({
    label: tool.displayName || tool.name || tool.toolKey,
    value: tool.toolKey,
  }));
  for (const key of formData.value.writeToolWhitelist) {
    if (!choices.some((item) => item.value === key)) {
      choices.push({ label: key, value: key });
    }
  }
  return choices;
});

const maxTurnsPlaceholder = computed(() => {
  const current = limits.value;
  return current
    ? t(`${NS}.form.maxTurnsPlaceholder`, {
        default: current.maxTurnsDefault,
        min: current.maxTurnsMin,
        max: current.maxTurnsMax,
      })
    : '';
});

const timeoutPlaceholder = computed(() => {
  const current = limits.value;
  return current
    ? t(`${NS}.form.timeoutPlaceholder`, {
        default: current.timeoutSecondsDefault,
        min: current.timeoutSecondsMin,
        max: current.timeoutSecondsMax,
      })
    : '';
});

const previewText = computed(() =>
  (preview.value?.nextFireTimes ?? [])
    .map((time) => formatDateTime(time) || time)
    .join(', '),
);

const summaryText = computed(() => {
  const model = formData.value;
  const agent =
    options.value?.agents.find((item) => item.id === model.agentId)?.name ??
    editing.value?.agentName ??
    '';
  const scheduleText =
    model.scheduleKind === 'custom' && !model.customCron.trim()
      ? ''
      : formatSchedule(buildAutoTaskSchedule(model), t);
  const recipientNames = model.recipientUserIds.map(
    (id) => recipientLabels.value[id] ?? id,
  );
  return buildAutoTaskSummary(
    {
      agentName: agent,
      prompt: model.taskPrompt,
      recipientNames,
      scheduleText,
    },
    t,
  );
});

function clearPreviewTimer() {
  if (previewTimer) {
    clearTimeout(previewTimer);
    previewTimer = undefined;
  }
}

function schedulePreviewLater() {
  clearPreviewTimer();
  preview.value = null;
  previewError.value = '';
  previewTimer = setTimeout(() => {
    previewTimer = undefined;
    void schedulePreview();
  }, 300);
}

async function schedulePreview() {
  const model = formData.value;
  if (
    model.scheduleKind === 'manual' ||
    (model.scheduleKind === 'custom' && !model.customCron.trim())
  ) {
    preview.value = null;
    previewLoading.value = false;
    return;
  }
  const seq = ++previewSeq;
  previewLoading.value = true;
  previewError.value = '';
  try {
    const result = await aiAutoTaskPreview(buildAutoTaskSchedule(model));
    if (seq === previewSeq) {
      preview.value = result;
    }
  } catch (caught) {
    if (seq === previewSeq) {
      preview.value = null;
      previewError.value = autoTaskErrorMessage(
        caught,
        t(`${NS}.form.schedulePreviewFailed`),
      );
    }
  } finally {
    if (seq === previewSeq) {
      previewLoading.value = false;
    }
  }
}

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
  preview.value = null;
  previewError.value = '';
  const currentUser = loaded?.currentUser;
  recipientLabels.value = currentUser?.id
    ? { [currentUser.id]: currentUser.name }
    : {};
  formData.value = record
    ? autoTaskFormFromRecord(record)
    : createEmptyAutoTaskForm(currentUser?.id);
  clearPreviewTimer();
  void schedulePreview();
}

function statusOf(field: AutoTaskFormField): '' | 'error' {
  return fieldErrors.value[field] ? 'error' : '';
}

function helpOf(field: AutoTaskFormField): string | undefined {
  return fieldErrors.value[field];
}

function applyErrors(errors: AutoTaskFormError[]) {
  const next: Partial<Record<AutoTaskFormField, string>> = {};
  for (const error of errors) {
    if (!next[error.field]) {
      next[error.field] = t(error.messageKey, error.params);
    }
  }
  fieldErrors.value = next;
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
  applyErrors(errors);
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
        <div class="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Select
            v-model:value="formData.scheduleKind"
            class="w-full"
            :options="scheduleKindChoices"
            @change="schedulePreviewLater"
          />
          <Select
            v-if="formData.scheduleKind === 'weekly'"
            v-model:value="formData.weekDay"
            class="w-full"
            :options="weekdayChoices"
            :placeholder="$t('pages.ai.agentRun.autoTask.form.weekDay')"
            @change="schedulePreviewLater"
          />
          <InputNumber
            v-else-if="formData.scheduleKind === 'monthly'"
            v-model:value="formData.dayOfMonth"
            class="w-full"
            :max="31"
            :min="1"
            :placeholder="$t('pages.ai.agentRun.autoTask.form.dayOfMonth')"
            :precision="0"
            @change="schedulePreviewLater"
          />
          <Input
            v-else-if="formData.scheduleKind === 'custom'"
            v-model:value="formData.customCron"
            allow-clear
            :maxlength="AUTO_TASK_CRON_MAX"
            :placeholder="
              $t('pages.ai.agentRun.autoTask.form.customCronPlaceholder')
            "
            @change="schedulePreviewLater"
          />
          <div
            v-if="
              formData.scheduleKind === 'daily' ||
              formData.scheduleKind === 'weekly' ||
              formData.scheduleKind === 'monthly'
            "
            class="grid grid-cols-2 gap-2"
          >
            <Select
              v-model:value="hourValue"
              class="w-full"
              :options="hourChoices"
              :placeholder="$t('pages.ai.agentRun.autoTask.form.time')"
              @change="schedulePreviewLater"
            />
            <Select
              v-model:value="minuteValue"
              class="w-full"
              :options="minuteChoices"
              :placeholder="$t('pages.ai.agentRun.autoTask.form.time')"
              @change="schedulePreviewLater"
            />
          </div>
        </div>
        <div class="text-muted-foreground mt-2 text-xs">
          <span v-if="previewLoading">…</span>
          <template v-else-if="preview">
            <span v-if="!preview.valid" class="text-destructive">
              {{ preview.error }}
            </span>
            <span v-else-if="preview.nextFireTimes.length > 0">
              {{
                $t('pages.ai.agentRun.autoTask.form.schedulePreview', {
                  times: previewText,
                })
              }}
            </span>
            <span v-else>
              {{ $t('pages.ai.agentRun.autoTask.form.schedulePreviewEmpty') }}
            </span>
          </template>
          <span v-else-if="previewError" class="text-destructive">
            {{ previewError }}
          </span>
        </div>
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

      <Collapse ghost size="small">
        <CollapsePanel
          key="advanced"
          :header="$t('pages.ai.agentRun.autoTask.form.advanced')"
        >
          <p class="text-muted-foreground mb-3 text-xs">
            {{ $t('pages.ai.agentRun.autoTask.form.advancedHint') }}
          </p>
          <div class="grid grid-cols-1 gap-x-4 sm:grid-cols-2">
            <FormItem
              :help="helpOf('maxTurns')"
              :label="$t('pages.ai.agentRun.autoTask.form.maxTurns')"
              :validate-status="statusOf('maxTurns')"
            >
              <InputNumber
                v-model:value="formData.maxTurns"
                class="w-full"
                :max="limits?.maxTurnsMax"
                :min="limits?.maxTurnsMin"
                :placeholder="maxTurnsPlaceholder"
                :precision="0"
              />
            </FormItem>
            <FormItem
              :help="helpOf('timeoutSeconds')"
              :label="$t('pages.ai.agentRun.autoTask.form.timeoutSeconds')"
              :validate-status="statusOf('timeoutSeconds')"
            >
              <InputNumber
                v-model:value="formData.timeoutSeconds"
                class="w-full"
                :max="limits?.timeoutSecondsMax"
                :min="limits?.timeoutSecondsMin"
                :placeholder="timeoutPlaceholder"
                :precision="0"
              />
            </FormItem>
            <FormItem
              :help="helpOf('budgetTokens')"
              :label="$t('pages.ai.agentRun.autoTask.form.budgetTokens')"
              :validate-status="statusOf('budgetTokens')"
            >
              <InputNumber
                v-model:value="formData.budgetTokens"
                class="w-full"
                :min="0"
                :placeholder="
                  $t('pages.ai.agentRun.autoTask.form.budgetPlaceholder')
                "
                :precision="0"
              />
            </FormItem>
            <FormItem
              :help="$t('pages.ai.agentRun.autoTask.form.identityHelp')"
              :label="$t('pages.ai.agentRun.autoTask.form.runIdentity')"
            >
              <Select
                v-model:value="formData.runIdentity"
                class="w-full"
                :options="identityChoices"
              />
            </FormItem>
          </div>
          <FormItem
            v-if="formData.runIdentity !== 'system'"
            :help="helpOf('writeToolWhitelist')"
            :label="$t('pages.ai.agentRun.autoTask.form.writeTools')"
            :validate-status="statusOf('writeToolWhitelist')"
          >
            <Select
              v-model:value="formData.writeToolWhitelist"
              allow-clear
              class="w-full"
              mode="multiple"
              :options="writeToolChoices"
              option-filter-prop="label"
              :placeholder="
                $t('pages.ai.agentRun.autoTask.form.writeToolsPlaceholder')
              "
            />
          </FormItem>
          <p v-else class="text-muted-foreground mb-4 text-xs">
            {{ $t('pages.ai.agentRun.autoTask.form.writeToolsSystemHint') }}
          </p>
          <FormItem
            :label="$t('pages.ai.agentRun.autoTask.form.retryOnFailure')"
          >
            <Switch v-model:checked="formData.retryOnFailure" />
          </FormItem>
          <FormItem
            :help="helpOf('description')"
            :label="$t('pages.ai.agentRun.autoTask.form.description')"
            :validate-status="statusOf('description')"
          >
            <TextArea
              v-model:value="formData.description"
              allow-clear
              :maxlength="limits?.descriptionMaxChars"
              :placeholder="
                $t('pages.ai.agentRun.autoTask.form.descriptionPlaceholder')
              "
              :rows="2"
            />
          </FormItem>
        </CollapsePanel>
      </Collapse>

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
