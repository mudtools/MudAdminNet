<script setup lang="tsx">
import type { LoginLog } from '@/api/monitor/logininfo/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed, ref } from 'vue';

import { useVbenModal } from '@/components';
import { resolveClientPlatformLabel } from '@/utils/client-platform';
import { renderBrowserIcon, renderDict, renderOsIcon } from '@/utils/render';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Descriptions } from 'antdv-next';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const loginInfo = ref<LoginLog>();
const [BasicModal, modalApi] = useVbenModal({
  onOpenChange: (isOpen) => {
    if (!isOpen) {
      return null;
    }
    const record = modalApi.getData() as LoginLog;
    loginInfo.value = record;
  },
  onClosed() {
    loginInfo.value = undefined;
  },
});

const items = computed<DescriptionsProps['items']>(() => {
  if (!loginInfo.value) {
    return [];
  }
  const data = loginInfo.value;
  const platformLabel = resolveClientPlatformLabel(data.clientKey, t);
  const platformContent =
    data.clientKey && platformLabel !== data.clientKey
      ? `${platformLabel}（${data.clientKey}）`
      : platformLabel;
  return [
    {
      label: t('pages.monitor.logininfo.status'),
      content: renderDict(data.status, DictEnum.SYS_COMMON_STATUS),
    },
    {
      label: t('pages.monitor.logininfo.platform'),
      content: platformContent,
    },
    {
      label: t('pages.monitor.logininfo.deviceType'),
      content: data.deviceType
        ? renderDict(data.deviceType, DictEnum.SYS_DEVICE_TYPE)
        : '-',
    },
    {
      label: t('pages.monitor.logininfo.account'),
      content: data.userName || '-',
    },
    {
      label: t('pages.monitor.logininfo.ipaddr'),
      content: data.ipaddr || '-',
    },
    {
      label: t('pages.monitor.logininfo.ipLocation'),
      content: data.loginLocation || '-',
    },
    {
      label: t('pages.monitor.logininfo.loginTime'),
      content: formatDateTime(data.loginTime) || '-',
    },
    {
      label: t('pages.monitor.logininfo.loginMessage'),
      content: (
        <span
          class={{
            'font-semibold': true,
            // 注册成功日志已归一为 0，非 0 统一按失败标红
            'text-red-500': data.status !== '0',
          }}
        >
          {data.msg}
        </span>
      ),
    },
    {
      label: t('pages.monitor.logininfo.device'),
      content: (
        <div class="flex items-center gap-[6px]">
          {renderOsIcon(data.os, 'shrink-0')}
          {data.os || '-'}
        </div>
      ),
    },
    {
      label: t('pages.monitor.logininfo.browser'),
      content: (
        <div class="flex items-center gap-[6px]">
          {renderBrowserIcon(data.browser, 'shrink-0')}
          {data.browser || '-'}
        </div>
      ),
    },
  ];
});
</script>

<template>
  <BasicModal
    :footer="false"
    :fullscreen-button="false"
    :width="550"
    :title="$t('pages.monitor.logininfo.detail')"
  >
    <Descriptions
      v-if="loginInfo"
      :column="1"
      :items="items"
      bordered
      size="small"
    />
  </BasicModal>
</template>
