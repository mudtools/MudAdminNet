<script setup lang="tsx">
import type { OperationLog } from '@/api/monitor/operlog/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed, shallowRef } from 'vue';

import { useVbenDrawer } from '@/components';
import {
  renderDict,
  renderHttpMethodTag,
  renderJsonPreview,
} from '@/utils/render';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { useClipboard } from '@vueuse/core';
import { Descriptions, Tag } from 'antdv-next';

const [BasicDrawer, drawerApi] = useVbenDrawer({
  onOpenChange: handleOpenChange,
  onClosed() {
    currentLog.value = null;
  },
});

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const currentLog = shallowRef<null | OperationLog>(null);
function handleOpenChange(open: boolean) {
  if (!open) {
    return null;
  }
  const { record } = drawerApi.getData() as { record: OperationLog };
  currentLog.value = record;
}

const { copy } = useClipboard({ legacy: true });
async function handleCopyTraceId(traceId: string) {
  await copy(traceId);
  window.message.success(t('pages.monitor.operlog.traceCopied'));
}

const actionInfo = computed(() => {
  if (!currentLog.value) {
    return '-';
  }
  const data = currentLog.value;
  return t('pages.monitor.operlog.account', {
    deptName: data.deptName ?? '',
    operIp: data.operIp ?? '',
    operLocation: data.operLocation ?? '',
    operName: data.operName ?? '',
  });
});

const items = computed<DescriptionsProps['items']>(() => {
  if (!currentLog.value) {
    return [];
  }
  const data = currentLog.value;
  const traceId = data.traceId;
  return [
    {
      label: t('pages.monitor.operlog.logId'),
      content: data.operId,
    },
    {
      label: t('pages.monitor.operlog.result'),
      content: renderDict(data.status, DictEnum.SYS_COMMON_STATUS),
    },
    {
      label: t('pages.monitor.operlog.module'),
      content: (
        <div class="flex items-center gap-2">
          <Tag>{data.title}</Tag>
          {data.action ? <Tag color="blue">{data.action}</Tag> : null}
          {renderDict(data.businessType, DictEnum.SYS_OPER_TYPE)}
        </div>
      ),
    },
    {
      label: t('pages.monitor.operlog.target'),
      content: data.targetType
        ? data.targetId
          ? `${data.targetType}:${data.targetId}`
          : data.targetType
        : (data.targetId ?? '-'),
    },
    {
      label: t('pages.monitor.operlog.info'),
      content: actionInfo.value,
    },
    {
      label: t('pages.monitor.operlog.request'),
      content: (
        <div class="flex items-center gap-2">
          {renderHttpMethodTag(data.requestMethod)}
          {data.operUrl}
        </div>
      ),
    },
    {
      label: t('pages.monitor.operlog.traceId'),
      content: traceId ? (
        <div class="flex items-center gap-2">
          <span class="font-mono text-xs">{traceId}</span>
          <a class="text-xs" onClick={() => handleCopyTraceId(traceId)}>
            {t('pages.monitor.operlog.copy')}
          </a>
        </div>
      ) : (
        '-'
      ),
    },
    data.errorMsg
      ? {
          label: t('pages.monitor.operlog.errorMsg'),
          content: (
            <div class="max-h-[300px] overflow-auto font-semibold text-red-600">
              {data.errorMsg}
            </div>
          ),
        }
      : undefined,
    {
      label: t('pages.monitor.operlog.method'),
      content: data.method,
    },
    {
      label: t('pages.monitor.operlog.requestParam'),
      content: (
        <div class="max-h-[300px] overflow-y-auto">
          {renderJsonPreview(data.operParam)}
        </div>
      ),
    },
    data.jsonResult
      ? {
          label: t('pages.monitor.operlog.responseParam'),
          content: (
            <div class="max-h-[300px] overflow-y-auto">
              {renderJsonPreview(data.jsonResult)}
            </div>
          ),
        }
      : undefined,
    {
      label: t('pages.monitor.operlog.requestCost'),
      content: `${data.costTime} ms`,
    },
    {
      label: t('pages.monitor.operlog.operTime'),
      content: formatDateTime(data.operTime) || '-',
    },
  ].filter(Boolean) as DescriptionsProps['items'];
});
</script>

<template>
  <BasicDrawer
    :footer="false"
    :size="600"
    :title="t('pages.monitor.operlog.viewTitle')"
  >
    <Descriptions
      :classes="{ label: 'min-w-[120px]' }"
      :column="1"
      :items="items"
      bordered
      size="small"
    />
  </BasicDrawer>
</template>
