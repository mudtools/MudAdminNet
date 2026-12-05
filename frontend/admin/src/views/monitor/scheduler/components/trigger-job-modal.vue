<script setup lang="ts">
import type { JobInfo } from '@/api/monitor/job/model';

import { computed, ref, shallowRef } from 'vue';

import { triggerJob } from '@/api/monitor/job';
import { useVbenModal } from '@/components';
import { FormTextArea as Textarea } from '@/components/global/form';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Form, FormItem, Switch, Tag } from 'antdv-next';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const [BasicModal, modalApi] = useVbenModal({
  onConfirm: handleConfirm,
  onOpenChange(open) {
    if (!open) {
      return null;
    }
    const { record } = modalApi.getData() as { record: JobInfo };
    current.value = record;
    override.value = false;
    jobParams.value = record.jobParams ?? '';
    wfContext.value = '';
  },
  onClosed() {
    current.value = null;
  },
});

const current = shallowRef<JobInfo | null>(null);
const override = ref(false);
const jobParams = ref('');
const wfContext = ref('');

const title = computed(() =>
  current.value
    ? t('pages.monitor.scheduler.trigger.titleWithName', {
        name: current.value.name,
      })
    : t('pages.monitor.scheduler.trigger.title'),
);

const defaultParamsHint = computed(
  () =>
    current.value?.jobParams ||
    t('pages.monitor.scheduler.trigger.noDefaultParams'),
);

/** 返回 undefined 表示 JSON 非法（已提示），空串表示显式覆盖为空 */
function parseJson(label: string, text: string): null | string | undefined {
  const value = text.trim();
  if (!value) {
    return '';
  }
  try {
    JSON.parse(value);
    return value;
  } catch {
    window.message.error(
      t('pages.monitor.scheduler.trigger.invalidJson', { label }),
    );
    return undefined;
  }
}

async function handleConfirm() {
  const row = current.value;
  if (!row) {
    return;
  }

  // 关闭覆盖时传 null：沿用执行端注册的默认参数；开启后传字符串（含空串）
  let params: null | string = null;
  let context: null | string = null;
  if (override.value) {
    const parsedParams = parseJson(
      t('pages.monitor.scheduler.trigger.jobParams'),
      jobParams.value,
    );
    if (parsedParams === undefined) {
      return;
    }
    const parsedContext = parseJson(
      t('pages.monitor.scheduler.trigger.wfContext'),
      wfContext.value,
    );
    if (parsedContext === undefined) {
      return;
    }
    params = parsedParams;
    context = parsedContext;
  }

  modalApi.setState({ confirmLoading: true });
  try {
    await triggerJob({ name: row.name, jobParams: params, wfContext: context });
    window.message.success(
      t('pages.monitor.scheduler.trigger.submitted', { name: row.name }),
    );
    modalApi.close();
  } finally {
    modalApi.setState({ confirmLoading: false });
  }
}
</script>

<template>
  <BasicModal :close-on-click-modal="false" :title="title" :width="600">
    <Form :label-col="FORM_LABEL_COL" layout="horizontal">
      <FormItem :label="$t('pages.monitor.scheduler.trigger.executor')">
        <div class="flex items-center gap-2">
          <span>{{ current?.name }}</span>
          <Tag v-if="current">{{ current.group }}</Tag>
        </div>
      </FormItem>
      <FormItem :label="$t('pages.monitor.scheduler.trigger.defaultParams')">
        <div
          class="text-muted-foreground max-h-[120px] overflow-y-auto text-xs break-all"
        >
          {{ defaultParamsHint }}
        </div>
      </FormItem>
      <FormItem :label="$t('pages.monitor.scheduler.trigger.overrideParams')">
        <Switch v-model:checked="override" />
        <span class="text-muted-foreground ml-2 text-xs">
          {{ $t('pages.monitor.scheduler.trigger.overrideHint') }}
        </span>
      </FormItem>
      <template v-if="override">
        <FormItem :label="$t('pages.monitor.scheduler.trigger.jobParams')">
          <Textarea
            v-model:value="jobParams"
            :rows="4"
            class="w-full font-mono"
            :placeholder="
              $t('pages.monitor.scheduler.trigger.jobParamsPlaceholder')
            "
          />
        </FormItem>
        <FormItem :label="$t('pages.monitor.scheduler.trigger.wfContext')">
          <Textarea
            v-model:value="wfContext"
            :rows="3"
            class="w-full font-mono"
            :placeholder="
              $t('pages.monitor.scheduler.trigger.wfContextPlaceholder')
            "
          />
        </FormItem>
      </template>
    </Form>
    <div class="text-muted-foreground text-xs">
      {{ $t('pages.monitor.scheduler.trigger.note') }}
    </div>
  </BasicModal>
</template>
