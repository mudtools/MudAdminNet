<script setup lang="tsx">
import type { OperationLog } from '@/api/monitor/operlog/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed, shallowRef } from 'vue';

import { useVbenDrawer } from '@/components';
import { resolveClientPlatformLabel } from '@/utils/client-platform';
import {
  renderDict,
  renderHttpMethodTag,
  renderJsonPreview,
} from '@/utils/render';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { useClipboard } from '@vueuse/core';
import { Descriptions, Tag } from 'antdv-next';

import { renderOperation, renderTarget } from './data';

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

const items = computed<DescriptionsProps['items']>(() => {
  if (!currentLog.value) {
    return [];
  }
  const data = currentLog.value;
  const traceId = data.traceId;
  const isFailed = Number(data.status) === 1;
  const platformLabel = resolveClientPlatformLabel(data.clientKey, t);
  const platformContent =
    data.clientKey && platformLabel !== data.clientKey
      ? `${platformLabel}（${data.clientKey}）`
      : platformLabel;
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
        <div class="flex flex-wrap items-center gap-2">
          <Tag>{renderOperation(data)}</Tag>
          {renderDict(data.businessType, DictEnum.SYS_OPER_TYPE)}
        </div>
      ),
    },
    {
      label: t('pages.monitor.operlog.target'),
      content: renderTarget(data),
    },
    {
      label: t('pages.monitor.operlog.operator'),
      content: data.operName || '-',
    },
    {
      label: t('pages.monitor.operlog.deptName'),
      content: data.deptName || '-',
    },
    {
      label: t('pages.monitor.operlog.sourceTerminal'),
      content: (
        <div class="flex flex-col gap-1">
          <span>{platformContent}</span>
          <span class="text-xs opacity-60">{data.clientKey || '-'}</span>
        </div>
      ),
    },
    {
      label: t('pages.monitor.operlog.deviceType'),
      content: data.deviceType
        ? renderDict(data.deviceType, DictEnum.SYS_DEVICE_TYPE)
        : '-',
    },
    {
      label: t('pages.monitor.operlog.browser'),
      content: data.browser || '-',
    },
    {
      label: t('pages.monitor.operlog.os'),
      content: data.os || '-',
    },
    {
      label: t('pages.monitor.operlog.ipAddress'),
      content: data.operIp || '-',
    },
    {
      label: t('pages.monitor.operlog.ipLocation'),
      content: data.operLocation || '-',
    },
    {
      label: t('pages.monitor.operlog.request'),
      content: (
        <div class="flex items-start gap-2 break-all">
          {renderHttpMethodTag(data.requestMethod || '')}
          <span class="break-all">{data.operUrl || '-'}</span>
        </div>
      ),
    },
    {
      label: t('pages.monitor.operlog.traceId'),
      content: traceId ? (
        <div class="flex items-center gap-2">
          <span class="font-mono text-xs break-all">{traceId}</span>
          <a class="text-xs" onClick={() => handleCopyTraceId(traceId)}>
            {t('pages.monitor.operlog.copy')}
          </a>
        </div>
      ) : (
        '-'
      ),
    },
    isFailed
      ? {
          label: t('pages.monitor.operlog.errorMsg'),
          content: (
            <div class="max-h-[300px] overflow-auto font-semibold break-all whitespace-pre-wrap text-red-600">
              {data.errorMsg || t('pages.monitor.operlog.failReasonFallback')}
            </div>
          ),
        }
      : undefined,
    {
      label: t('pages.monitor.operlog.method'),
      content: <span class="break-all">{data.method || '-'}</span>,
    },
    {
      label: t('pages.monitor.operlog.requestParam'),
      content: (
        <div class="max-h-[300px] overflow-auto">
          {renderJsonPreview(data.operParam)}
        </div>
      ),
    },
    data.jsonResult
      ? {
          label: t('pages.monitor.operlog.responseParam'),
          content: (
            <div class="max-h-[300px] overflow-auto">
              {renderJsonPreview(data.jsonResult)}
            </div>
          ),
        }
      : undefined,
    {
      label: t('pages.monitor.operlog.cost'),
      content: data.costTime == null ? '-' : `${data.costTime} ms`,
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
