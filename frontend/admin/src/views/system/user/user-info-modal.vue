<script setup lang="tsx">
import type { ID } from '@/api/common';
import type { User } from '@/api/system/user/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed, shallowRef } from 'vue';

import { findUserInfo } from '@/api/system/user';
import { useVbenModal } from '@/components';
import { DictTag } from '@/components/dict';
import { getDictOptions } from '@/utils/dict';
import { DictEnum, formatDateTime, parseDate } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Descriptions, Tag } from 'antdv-next';
import dayjs from 'dayjs';
import duration from 'dayjs/plugin/duration';
import relativeTime from 'dayjs/plugin/relativeTime';

dayjs.extend(duration);
dayjs.extend(relativeTime);

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const [BasicModal, modalApi] = useVbenModal({
  onOpenChange: handleOpenChange,
  onClosed() {
    currentUser.value = null;
  },
});

interface UserWithNames extends User {
  postNames: string[];
  roleNames: string[];
}
const currentUser = shallowRef<null | UserWithNames>(null);

async function handleOpenChange(open: boolean) {
  if (!open) {
    return null;
  }
  modalApi.modalLoading(true);

  const { userId } = modalApi.getData() as { userId: ID };
  const response = await findUserInfo(userId);
  // 外部的roleIds postIds才是真正对应的  新增时为空
  // posts有为Null的情况 需要给默认值
  const { postIds = [], posts = [], roleIds = [], roles = [], user } = response;

  const postNames = posts
    .filter((item) => postIds.includes(item.postId))
    .map((item) => item.postName);

  const roleNames = roles
    .filter((item) => roleIds.includes(item.roleId))
    .map((item) => item.roleName);

  (user as UserWithNames).postNames = postNames;
  (user as UserWithNames).roleNames = roleNames;
  // 赋值
  currentUser.value = user as UserWithNames;

  modalApi.modalLoading(false);
}

const mixInfo = computed(() => {
  if (!currentUser.value) {
    return '-';
  }
  const { deptName, nickName, userName } = currentUser.value;
  return `${userName} / ${nickName} / ${deptName ?? '-'}`;
});

const diffLoginTime = computed(() => {
  if (!currentUser.value) {
    return '-';
  }
  const { loginDate } = currentUser.value;
  const loginAt = parseDate(loginDate);
  if (!loginAt) {
    return '';
  }
  // 默认en显示
  dayjs.locale('zh-cn');
  // 计算相差秒数
  const diffSeconds = dayjs().diff(loginAt, 'second');
  /**
   * 转为时间显示(x月 x天)
   * https://dayjs.fenxianglu.cn/category/duration.html#%E4%BA%BA%E6%80%A7%E5%8C%96
   *
   */
  const diffText = dayjs.duration(diffSeconds, 'seconds').humanize();
  return diffText;
});

const statusOptions = getDictOptions(DictEnum.SYS_NORMAL_DISABLE);
const items = computed<DescriptionsProps['items']>(() => {
  if (!currentUser.value) {
    return [];
  }
  const { userId, status } = currentUser.value;
  return [
    { label: t('pages.system.user.uniqueId'), content: userId },

    { label: t('pages.system.user.info'), content: mixInfo.value },
    {
      label: t('pages.system.user.phone'),
      content: currentUser.value.phoneNumber || '-',
    },
    {
      label: t('pages.system.user.email'),
      content: currentUser.value.email || '-',
    },
    {
      label: t('pages.system.user.post'),
      content: (
        <div class="flex flex-wrap gap-0.5">
          {currentUser.value.postNames.map((item) => (
            <Tag key={item}>{item}</Tag>
          ))}
        </div>
      ),
    },
    {
      label: t('pages.system.user.rolePermission'),
      content: (
        <div class="flex flex-wrap gap-0.5">
          {currentUser.value.roleNames.map((item) => (
            <Tag key={item}>{item}</Tag>
          ))}
        </div>
      ),
    },
    {
      label: t('pages.common.createTime'),
      content: formatDateTime(currentUser.value.createTime) || '-',
    },
    {
      label: t('pages.system.user.status'),
      content: <DictTag dicts={statusOptions} value={status} />,
    },
    {
      label: t('pages.system.user.lastLoginIp'),
      content: currentUser.value.loginIp || '-',
    },
    {
      label: t('pages.system.user.lastLoginTime'),
      content: (
        <>
          <span>{formatDateTime(currentUser.value.loginDate) || '-'}</span>
          {diffLoginTime.value && (
            <Tag class="ml-2" color="processing">
              {t('pages.system.user.timeAgo', { time: diffLoginTime.value })}
            </Tag>
          )}
        </>
      ),
    },
    {
      label: t('pages.system.user.remark'),
      content: currentUser.value.remark || '-',
    },
  ];
});
</script>

<template>
  <BasicModal
    :footer="false"
    :fullscreen-button="false"
    :title="$t('pages.system.user.info')"
  >
    <Descriptions
      v-if="currentUser"
      size="small"
      :column="1"
      bordered
      :items="items"
    />
  </BasicModal>
</template>
