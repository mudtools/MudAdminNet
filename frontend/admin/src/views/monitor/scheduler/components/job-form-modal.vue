<script setup lang="ts">
import type { CustomJobExecutor, JobInfo } from '@/api/monitor/job/model';

import type { JobFormError, JobFormModel, JobTriggerType } from '../shared';

import { computed, ref } from 'vue';

import { addCustomJob, jobExecutors, updateCustomJob } from '@/api/monitor/job';
import { useVbenModal } from '@/components';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import {
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
  RadioGroup,
  Select,
  Switch,
  TextArea,
} from 'antdv-next';

import {
  clearJobTriggerFields,
  createEmptyJobForm,
  errorMessage,
  fillJobFormErrorField,
  JOB_FORM_LIMITS,
  jobFormFromRecord,
  matchJobFormErrorField,
  toCustomJobRequest,
  validateJobForm,
} from '../shared';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const editing = ref<JobInfo | null>(null);
const executors = ref<CustomJobExecutor[]>([]);
const formData = ref<JobFormModel>(createEmptyJobForm());
const fieldErrors = ref<Record<string, string>>({});

const title = computed(() =>
  editing.value
    ? t('pages.monitor.scheduler.job.form.titleEdit')
    : t('pages.monitor.scheduler.job.form.titleAdd'),
);

const triggerTypeOptions = computed(() => [
  {
    label: t('pages.monitor.scheduler.enum.cron'),
    value: 'cron',
  },
  {
    label: t('pages.monitor.scheduler.enum.interval'),
    value: 'interval',
  },
  {
    label: t('pages.monitor.scheduler.enum.manualOnly'),
    value: 'manual',
  },
]);

const triggerType = computed<JobTriggerType>({
  get: () => formData.value.triggerType,
  set(value) {
    clearJobTriggerFields(formData.value, value);
    const next = { ...fieldErrors.value };
    delete next.cronExpression;
    delete next.intervalSeconds;
    fieldErrors.value = next;
  },
});

const executorOptions = computed(() => {
  const options = executors.value.map((item) => ({
    label: item.description ? `${item.name} · ${item.description}` : item.name,
    value: item.name,
  }));
  // 编辑已锁定的执行器可能已从开放目录移除（如执行器下线），仍需可见可选
  if (
    editing.value?.executor &&
    !options.some((item) => item.value === editing.value?.executor)
  ) {
    options.push({
      label: editing.value.executor,
      value: editing.value.executor,
    });
  }
  return options;
});

const selectedExecutor = computed(
  () =>
    executors.value.find((item) => item.name === formData.value.executorName) ??
    null,
);

function statusOf(field: string): '' | 'error' {
  return fieldErrors.value[field] ? 'error' : '';
}

function helpOf(field: string): string | undefined {
  return fieldErrors.value[field];
}

function applyErrors(errors: JobFormError[]) {
  fieldErrors.value = Object.fromEntries(
    errors.map((item) => [
      item.field,
      fillJobFormErrorField(
        t(item.messageKey, item.params),
        item.field,
        (key) => t(key),
      ),
    ]),
  );
}

const [BasicModal, modalApi] = useVbenModal({
  width: 640,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData<{ record?: JobInfo | null }>();
    editing.value = data.record ?? null;
    formData.value = editing.value
      ? jobFormFromRecord(editing.value)
      : createEmptyJobForm();
    fieldErrors.value = {};
    void loadExecutors();
    return null;
  },
  onClosed() {
    formData.value = createEmptyJobForm();
    fieldErrors.value = {};
  },
  onConfirm: handleConfirm,
});

async function loadExecutors() {
  try {
    executors.value = await jobExecutors();
  } catch (caught) {
    message.error(
      errorMessage(
        caught,
        t('pages.monitor.scheduler.job.form.loadExecutorFailed'),
      ),
    );
  }
}

async function handleConfirm() {
  const errors = validateJobForm(formData.value, executors.value);
  applyErrors(errors);
  if (errors.length > 0) {
    return;
  }

  modalApi.lock(true);
  modalApi.setState({ confirmLoading: true });
  try {
    const payload = toCustomJobRequest(formData.value);
    const jobId = editing.value?.jobId;
    if (jobId) {
      await updateCustomJob(jobId, payload);
    } else {
      await addCustomJob(payload);
    }
    message.success(t('pages.monitor.scheduler.job.form.saveSuccess'));
    emit('reload');
    await modalApi.close();
  } catch (caught) {
    const text = errorMessage(
      caught,
      t('pages.monitor.scheduler.job.form.saveFailed'),
    );
    const field = matchJobFormErrorField(text);
    if (field) {
      fieldErrors.value = { ...fieldErrors.value, [field]: text };
    } else {
      message.error(text);
    }
  } finally {
    modalApi.setState({ confirmLoading: false });
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title">
    <Form :label-col="FORM_LABEL_COL" :model="formData" layout="vertical">
      <FormItem
        :help="helpOf('jobName')"
        :label="$t('pages.monitor.scheduler.job.form.jobName')"
        :validate-status="statusOf('jobName')"
        required
      >
        <Input
          v-model:value="formData.jobName"
          allow-clear
          :maxlength="JOB_FORM_LIMITS.jobNameMax"
          :placeholder="$t('pages.monitor.scheduler.job.form.jobName')"
        />
      </FormItem>

      <FormItem
        :help="helpOf('executorName')"
        :label="$t('pages.monitor.scheduler.job.form.executorName')"
        :validate-status="statusOf('executorName')"
        required
      >
        <Select
          v-model:value="formData.executorName"
          allow-clear
          class="w-full"
          :disabled="!!editing"
          :options="executorOptions"
          :placeholder="$t('pages.monitor.scheduler.job.form.executorName')"
        />
        <div v-if="editing" class="text-muted-foreground mt-1 text-xs">
          {{ $t('pages.monitor.scheduler.job.form.executorLocked') }}
        </div>
      </FormItem>

      <FormItem
        :label="$t('pages.monitor.scheduler.job.form.triggerType')"
        required
      >
        <RadioGroup
          v-model:value="triggerType"
          button-style="solid"
          :options="triggerTypeOptions"
          option-type="button"
        />
      </FormItem>

      <FormItem
        v-if="formData.triggerType === 'cron'"
        :help="helpOf('cronExpression')"
        :label="$t('pages.monitor.scheduler.job.form.cronExpression')"
        :validate-status="statusOf('cronExpression')"
        required
      >
        <Input
          v-model:value="formData.cronExpression"
          allow-clear
          :maxlength="JOB_FORM_LIMITS.cronMax"
          placeholder="0 0 9 * * ?"
        />
      </FormItem>

      <FormItem
        v-if="formData.triggerType === 'interval'"
        :help="helpOf('intervalSeconds')"
        :label="$t('pages.monitor.scheduler.job.form.intervalSeconds')"
        :validate-status="statusOf('intervalSeconds')"
        required
      >
        <InputNumber
          v-model:value="formData.intervalSeconds"
          class="w-full"
          :max="JOB_FORM_LIMITS.intervalMax"
          :min="JOB_FORM_LIMITS.intervalMin"
          :precision="0"
        />
      </FormItem>

      <FormItem
        :extra="
          selectedExecutor?.paramsHint
            ? $t('pages.monitor.scheduler.job.form.paramsHint', {
                hint: selectedExecutor.paramsHint,
              })
            : undefined
        "
        :help="helpOf('jobParams')"
        :label="$t('pages.monitor.scheduler.job.form.jobParams')"
        :validate-status="statusOf('jobParams')"
        :required="!!selectedExecutor?.paramsRequired"
      >
        <TextArea
          v-model:value="formData.jobParams"
          allow-clear
          :maxlength="JOB_FORM_LIMITS.paramsMax"
          :rows="3"
          placeholder='{"key":"value"}'
        />
      </FormItem>

      <div class="grid grid-cols-1 gap-x-4 sm:grid-cols-2">
        <FormItem
          :help="helpOf('maxRetryTimes')"
          :label="$t('pages.monitor.scheduler.job.form.maxRetryTimes')"
          :validate-status="statusOf('maxRetryTimes')"
        >
          <InputNumber
            v-model:value="formData.maxRetryTimes"
            class="w-full"
            :max="JOB_FORM_LIMITS.retryTimesMax"
            :min="0"
            :precision="0"
          />
        </FormItem>
        <FormItem
          :help="helpOf('retryInterval')"
          :label="$t('pages.monitor.scheduler.job.form.retryInterval')"
          :validate-status="statusOf('retryInterval')"
        >
          <InputNumber
            v-model:value="formData.retryInterval"
            class="w-full"
            :max="JOB_FORM_LIMITS.retryIntervalMax"
            :min="JOB_FORM_LIMITS.retryIntervalMin"
            :precision="0"
          />
        </FormItem>
      </div>

      <FormItem
        :help="helpOf('description')"
        :label="$t('pages.monitor.scheduler.job.form.description')"
        :validate-status="statusOf('description')"
      >
        <TextArea
          v-model:value="formData.description"
          allow-clear
          :maxlength="JOB_FORM_LIMITS.descriptionMax"
          :rows="2"
        />
      </FormItem>

      <FormItem :label="$t('pages.monitor.scheduler.job.form.paused')">
        <Switch v-model:checked="formData.paused" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
