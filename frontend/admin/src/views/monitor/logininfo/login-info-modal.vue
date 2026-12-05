<script setup lang="tsx">
import type { LoginLog } from '@/api/monitor/logininfo/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed, ref } from 'vue';

import { useVbenModal } from '@/components';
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
  /**
   *  Windows 10 or Windows Server 2016 太长了 分割一下 详情依旧能看到详细的
   */
  let os = data.os;
  if (os) {
    const split = os.split(' or ');
    if (split.length === 2) {
      os = split[0]!;
    }
  }
  return [
    {
      label: t('pages.monitor.logininfo.status'),
      content: renderDict(data.status, DictEnum.SYS_COMMON_STATUS),
    },
    {
      label: t('pages.monitor.logininfo.platform'),
      content: data.clientKey?.toLowerCase(),
    },
    {
      label: t('pages.monitor.logininfo.accountInfo'),
      content: t('pages.monitor.logininfo.accountDetail', {
        detail: `${data.userName} / ${data.ipaddr} / ${data.loginLocation}`,
      }),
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
          {os}
        </div>
      ),
    },
    {
      label: t('pages.monitor.logininfo.browser'),
      content: (
        <div class="flex items-center gap-[6px]">
          {renderBrowserIcon(data.browser, 'shrink-0')}
          {data.browser}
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
