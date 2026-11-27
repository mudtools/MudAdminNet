<script setup lang="ts">
import type { JobInfo } from '@/api/monitor/job/model';

import { computed, ref, shallowRef } from 'vue';

import { triggerJob } from '@/api/monitor/job';
import { useVbenModal } from '@/components';
import { FormTextArea as Textarea } from '@/components/global/form';
import { FORM_LABEL_COL } from '@mud/foundation';
import { Form, FormItem, Switch, Tag } from 'antdv-next';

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
  current.value ? `手动触发 ${current.value.name}` : '手动触发',
);

const defaultParamsHint = computed(
  () => current.value?.jobParams || '执行器未声明默认参数',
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
    window.message.error(`${label}不是合法的 JSON`);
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
    const parsedParams = parseJson('任务参数', jobParams.value);
    if (parsedParams === undefined) {
      return;
    }
    const parsedContext = parseJson('流程上下文', wfContext.value);
    if (parsedContext === undefined) {
      return;
    }
    params = parsedParams;
    context = parsedContext;
  }

  modalApi.setState({ confirmLoading: true });
  try {
    await triggerJob({ name: row.name, jobParams: params, wfContext: context });
    window.message.success(`已提交 ${row.name} 到调度队列`);
    modalApi.close();
  } finally {
    modalApi.setState({ confirmLoading: false });
  }
}
</script>

<template>
  <BasicModal :close-on-click-modal="false" :title="title" :width="600">
    <Form :label-col="FORM_LABEL_COL" layout="horizontal">
      <FormItem label="执行器">
        <div class="flex items-center gap-2">
          <span>{{ current?.name }}</span>
          <Tag v-if="current">{{ current.group }}</Tag>
        </div>
      </FormItem>
      <FormItem label="默认参数">
        <div
          class="text-muted-foreground max-h-[120px] overflow-y-auto text-xs break-all"
        >
          {{ defaultParamsHint }}
        </div>
      </FormItem>
      <FormItem label="覆盖参数">
        <Switch v-model:checked="override" />
        <span class="text-muted-foreground ml-2 text-xs">
          仅本次触发生效，不修改执行端注册的默认参数
        </span>
      </FormItem>
      <template v-if="override">
        <FormItem label="任务参数">
          <Textarea
            v-model:value="jobParams"
            :rows="4"
            class="w-full font-mono"
            placeholder="JSON，留空表示本次以空参数执行"
          />
        </FormItem>
        <FormItem label="流程上下文">
          <Textarea
            v-model:value="wfContext"
            :rows="3"
            class="w-full font-mono"
            placeholder="JSON，仅工作流类执行器使用"
          />
        </FormItem>
      </template>
    </Form>
    <div class="text-muted-foreground text-xs">
      任务会进入调度器队列，由执行端（JobWorker）取走后执行，结果见「执行历史」。
    </div>
  </BasicModal>
</template>
