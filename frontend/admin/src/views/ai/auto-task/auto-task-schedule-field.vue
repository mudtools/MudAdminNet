<script setup lang="ts">
import type {
  AiAutoTaskScheduleKind,
  AiAutoTaskSchedulePreview,
} from '@mud/contracts/ai';

import { computed, onBeforeUnmount, ref } from 'vue';

import { aiAutoTaskPreview } from '@/api/ai/auto-task';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Input, InputNumber, Select } from 'antdv-next';

import {
  AUTO_TASK_CRON_MAX,
  AUTO_TASK_MESSAGE_NS as NS,
  weekdayLabel,
} from './auto-task';
import { autoTaskErrorMessage } from './auto-task-errors';
import { buildAutoTaskSchedule } from './auto-task-form';

const scheduleKind = defineModel<AiAutoTaskScheduleKind>('scheduleKind', {
  required: true,
});
const time = defineModel<string>('time', { required: true });
const weekDay = defineModel<number>('weekDay', { required: true });
const dayOfMonth = defineModel<number>('dayOfMonth', { required: true });
const customCron = defineModel<string>('customCron', { required: true });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const preview = ref<AiAutoTaskSchedulePreview | null>(null);
const previewLoading = ref(false);
const previewError = ref('');
let previewTimer: ReturnType<typeof setTimeout> | undefined;
let previewSeq = 0;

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
  get: () => time.value.slice(0, 2),
  set: (value: string) => {
    time.value = `${value}:${time.value.slice(3, 5) || '00'}`;
  },
});
const minuteValue = computed({
  get: () => time.value.slice(3, 5) || '00',
  set: (value: string) => {
    time.value = `${time.value.slice(0, 2) || '00'}:${value}`;
  },
});

const previewText = computed(() =>
  (preview.value?.nextFireTimes ?? [])
    .map((item) => formatDateTime(item) || item)
    .join(', '),
);

function clearPreviewTimer() {
  if (previewTimer) {
    clearTimeout(previewTimer);
    previewTimer = undefined;
  }
}

async function schedulePreview() {
  if (
    scheduleKind.value === 'manual' ||
    (scheduleKind.value === 'custom' && !customCron.value.trim())
  ) {
    preview.value = null;
    previewLoading.value = false;
    return;
  }
  const seq = ++previewSeq;
  previewLoading.value = true;
  previewError.value = '';
  try {
    const result = await aiAutoTaskPreview(
      buildAutoTaskSchedule({
        customCron: customCron.value,
        dayOfMonth: dayOfMonth.value,
        scheduleKind: scheduleKind.value,
        time: time.value,
        weekDay: weekDay.value,
      }),
    );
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

function schedulePreviewLater() {
  clearPreviewTimer();
  preview.value = null;
  previewError.value = '';
  previewTimer = setTimeout(() => {
    previewTimer = undefined;
    void schedulePreview();
  }, 300);
}

/** 表单回填后立即预览（不防抖），用户修改频率时再走防抖 */
function refreshPreview() {
  clearPreviewTimer();
  preview.value = null;
  previewError.value = '';
  void schedulePreview();
}

onBeforeUnmount(() => {
  clearPreviewTimer();
  previewSeq += 1;
});

defineExpose({ refreshPreview });
</script>

<template>
  <div>
    <div class="grid grid-cols-1 gap-3 sm:grid-cols-2">
      <Select
        v-model:value="scheduleKind"
        class="w-full"
        :options="scheduleKindChoices"
        @change="schedulePreviewLater"
      />
      <Select
        v-if="scheduleKind === 'weekly'"
        v-model:value="weekDay"
        class="w-full"
        :options="weekdayChoices"
        :placeholder="$t('pages.ai.agentRun.autoTask.form.weekDay')"
        @change="schedulePreviewLater"
      />
      <InputNumber
        v-else-if="scheduleKind === 'monthly'"
        v-model:value="dayOfMonth"
        class="w-full"
        :max="31"
        :min="1"
        :placeholder="$t('pages.ai.agentRun.autoTask.form.dayOfMonth')"
        :precision="0"
        @change="schedulePreviewLater"
      />
      <Input
        v-else-if="scheduleKind === 'custom'"
        v-model:value="customCron"
        allow-clear
        :maxlength="AUTO_TASK_CRON_MAX"
        :placeholder="
          $t('pages.ai.agentRun.autoTask.form.customCronPlaceholder')
        "
        @change="schedulePreviewLater"
      />
      <div
        v-if="
          scheduleKind === 'daily' ||
          scheduleKind === 'weekly' ||
          scheduleKind === 'monthly'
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
  </div>
</template>
