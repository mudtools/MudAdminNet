<script setup lang="tsx">
import type { SocialInfo } from '@/api/system/social/model';

import type { BindItem } from '../../oauth-common';

import { onMounted, ref } from 'vue';

import { authUnbinding } from '@/api';
import { socialList } from '@/api/system/social';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Alert, Avatar, Card, Empty, Tooltip } from 'antdv-next';

import { accountBindList, useOAuthBinding } from '../../oauth-common';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

interface BindItemWithInfo extends BindItem {
  info?: SocialInfo;
  bind?: boolean;
}

const bindList = ref<BindItemWithInfo[]>([]);

async function loadData() {
  const resp = await socialList();

  const list: BindItemWithInfo[] = [...accountBindList];
  list.forEach((item) => {
    /**
     * 平台转小写
     */
    item.bound = resp
      .map((social) => social.source.toLowerCase())
      .includes(item.source.toLowerCase());
    /**
     * 添加info信息
     */
    if (item.bound) {
      item.info = resp.find(
        (social) => social.source.toLowerCase() === item.source,
      );
    }
  });
  bindList.value = list;
}
onMounted(loadData);

/**
 * 解绑账号
 */
function handleUnbind(record: BindItemWithInfo) {
  if (!record.info) {
    return;
  }
  window.modal.confirm({
    content: t('pages.core.profile.accountBind.unbindConfirm', {
      source: record.source,
      userName: record.info.userName,
    }),
    async onOk() {
      await authUnbinding(record.info!.id);
      await loadData();
    },
    title: t('pages.common.tip'),
    type: 'warning',
  });
}

const simpleImage = Empty.PRESENTED_IMAGE_SIMPLE;

const { handleAuthBinding } = useOAuthBinding();
</script>

<template>
  <div class="flex flex-col gap-4 pb-4">
    <div
      v-if="bindList.length > 0"
      class="grid grid-cols-1 gap-4 p-4 lg:grid-cols-2 2xl:grid-cols-3"
    >
      <Card
        class="transition-shadow duration-300 hover:shadow-md"
        v-for="item in bindList"
        :key="item.source"
      >
        <div class="flex w-full items-center gap-4">
          <component
            :is="item.avatar"
            v-if="item.avatar"
            :style="item?.style ?? {}"
            class="size-[40px]"
          />
          <div class="flex flex-1 items-center justify-between">
            <div class="flex flex-col">
              <h4 class="mb-[4px] text-[14px] text-black/85 dark:text-white/85">
                {{ item.title }}
              </h4>
              <span class="text-black/45 dark:text-white/45">
                <template v-if="!item.bound">
                  {{ $t(item.description) }}
                </template>
                <template v-if="item.bound && item.info">
                  <Tooltip>
                    <template #title>
                      <div class="flex flex-col items-center gap-2 p-2">
                        <Avatar :size="36" :src="item.info.avatar" />
                        <div>
                          {{
                            $t('pages.core.profile.accountBind.bindTime', {
                              time: formatDateTime(item.info.createTime),
                            })
                          }}
                        </div>
                      </div>
                    </template>
                    <div class="cursor-pointer">
                      {{
                        $t('pages.core.profile.accountBind.bound', {
                          name: item.info.nickName,
                        })
                      }}
                    </div>
                  </Tooltip>
                </template>
              </span>
            </div>
            <!-- TODO: 这里有优化空间? -->
            <a-button
              size="small"
              :type="item.bound ? 'default' : 'link'"
              @click="
                item.bound ? handleUnbind(item) : handleAuthBinding(item.source)
              "
            >
              {{
                item.bound
                  ? $t('pages.core.profile.accountBind.unbind')
                  : $t('pages.core.profile.accountBind.bind')
              }}
            </a-button>
          </div>
        </div>
      </Card>
    </div>
    <div
      v-if="bindList.length === 0"
      class="flex items-center justify-center rounded-lg border py-4"
    >
      <Empty
        :image="simpleImage"
        :description="$t('pages.core.profile.accountBind.empty')"
      />
    </div>
    <div class="p-4 pt-0">
      <Alert :message="$t('pages.core.profile.accountBind.note')" type="info">
        <template #description>
          <p>
            {{ $t('pages.core.profile.accountBind.addTipBefore') }}
            <span class="font-bold">
              apps\web-antd\src\views\_core\oauth-common.ts
            </span>
            {{ $t('pages.core.profile.accountBind.addTipAfter') }}
          </p>
        </template>
      </Alert>
    </div>
  </div>
</template>

<style lang="scss" scoped>
/**
list item 间距
*/
:deep(.ant-list-item) {
  padding: 6px;
}
</style>
