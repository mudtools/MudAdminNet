<script setup lang="ts">
import type { ProfileProvider } from '@mud/shell/profile';

import { getUserProfile, listSocialBindings, unbindSocial } from '@/api';
import { BIZ_API_BASE_URL } from '@/config';
import { formatDateTime, resolveStorageUrl } from '@mud/foundation';
import { ProfilePage } from '@mud/shell/profile';
import { useI18n } from '@mud/ui/locales';

defineOptions({ name: 'BizProfile' });

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const sourceKeys: Record<string, string> = {
  dingtalk: 'dingtalk',
  feishu: 'feishu',
  gitee: 'gitee',
  github: 'github',
  qq: 'qq',
  twitter: 'twitter',
  wechat_enterprise: 'wechatEnterprise',
  wechat_open: 'wechatOpen',
  weibo: 'weibo',
  xiaomi: 'xiaomi',
};

function genderLabel(value?: string) {
  const gender = value && ['0', '1', '2'].includes(value) ? value : '2';
  return t(`dict.sys_user_gender.${gender}`);
}

function sourceLabel(value?: string) {
  const key = value ? sourceKeys[value] : undefined;
  return key
    ? t(`pages.home.profile.sources.${key}`)
    : value || t('pages.home.profile.thirdPartyAccount');
}

const provider: ProfileProvider = {
  loadBindings: async () =>
    (await listSocialBindings()).map((binding) => ({
      accountLabel:
        binding.nickName ||
        binding.userName ||
        binding.email ||
        t('pages.home.profile.bound'),
      createTime: binding.createTime,
      id: binding.id,
      source: binding.source ?? '',
      sourceLabel: sourceLabel(binding.source),
    })),
  loadSummary: async () => {
    const profile = await getUserProfile();
    const user = profile.user;
    if (!user) {
      throw new Error(t('pages.home.profile.profileUnavailable'));
    }
    const unset = t('pages.home.profile.unset');
    return {
      avatar: resolveStorageUrl(user.avatarUrl, BIZ_API_BASE_URL),
      items: [
        {
          label: t('pages.home.profile.account'),
          content: user.userName || unset,
        },
        {
          label: t('pages.home.profile.nickname'),
          content: user.nickName || unset,
        },
        { label: t('pages.home.profile.email'), content: user.email || unset },
        {
          label: t('pages.home.profile.phone'),
          content: user.phoneNumber || unset,
        },
        {
          label: t('pages.home.profile.sex'),
          content: genderLabel(user.gender),
        },
        {
          label: t('pages.home.profile.dept'),
          content: user.deptName || unset,
        },
        {
          label: t('pages.home.profile.lastLogin'),
          content:
            formatDateTime(user.loginDate) || t('pages.home.profile.noRecord'),
        },
        { label: t('pages.home.profile.userId'), content: user.userId },
      ],
      name:
        user.nickName || user.userName || t('pages.home.profile.defaultUser'),
      subtitle: user.deptName || t('pages.home.profile.noDept'),
      tags: [
        ...(profile.roleGroup
          ? [
              {
                color: 'blue',
                label: t('pages.home.profile.roleTag', {
                  role: profile.roleGroup,
                }),
              },
            ]
          : []),
        ...(profile.postGroup
          ? [
              {
                color: 'cyan',
                label: t('pages.home.profile.postTag', {
                  post: profile.postGroup,
                }),
              },
            ]
          : []),
      ],
    };
  },
  unbind: (id: string) => unbindSocial(id),
};
</script>

<template>
  <ProfilePage
    :provider="provider"
    :description="$t('pages.home.profile.description')"
    :title="$t('pages.home.profile.title')"
    icon="icon-[lucide--user-round]"
  />
</template>
