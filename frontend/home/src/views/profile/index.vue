<script setup lang="ts">
import type { ProfileProvider } from '@mud/shell/profile';

import { getUserProfile, listSocialBindings, unbindSocial } from '@/api';
import { BIZ_API_BASE_URL } from '@/config';
import { formatDateTime, resolveStorageUrl } from '@mud/foundation';
import { ProfilePage } from '@mud/shell/profile';

defineOptions({ name: 'BizProfile' });

const sourceNames: Record<string, string> = {
  dingtalk: '钉钉',
  feishu: '飞书',
  gitee: 'Gitee',
  github: 'GitHub',
  qq: 'QQ',
  twitter: 'Twitter',
  wechat_enterprise: '企业微信',
  wechat_open: '微信',
  weibo: '微博',
  xiaomi: '小米',
};

function genderLabel(value?: string) {
  return { '0': '男', '1': '女', '2': '未知' }[value ?? ''] ?? '未知';
}

function sourceLabel(value?: string) {
  return (value && sourceNames[value]) || value || '第三方账号';
}

const provider: ProfileProvider = {
  loadBindings: async () =>
    (await listSocialBindings()).map((binding) => ({
      accountLabel:
        binding.nickName || binding.userName || binding.email || '已绑定',
      createTime: binding.createTime,
      id: binding.id,
      source: binding.source ?? '',
      sourceLabel: sourceLabel(binding.source),
    })),
  loadSummary: async () => {
    const profile = await getUserProfile();
    const user = profile.user;
    if (!user) {
      throw new Error('个人资料不可用');
    }
    return {
      avatar: resolveStorageUrl(user.avatarUrl, BIZ_API_BASE_URL),
      items: [
        { label: '账号', content: user.userName || '未设置' },
        { label: '昵称', content: user.nickName || '未设置' },
        { label: '邮箱', content: user.email || '未设置' },
        { label: '手机号码', content: user.phoneNumber || '未设置' },
        { label: '性别', content: genderLabel(user.gender) },
        { label: '部门', content: user.deptName || '未设置' },
        {
          label: '最后登录时间',
          content: formatDateTime(user.loginDate) || '暂无记录',
        },
        { label: '用户 ID', content: user.userId },
      ],
      name: user.nickName || user.userName || '用户',
      subtitle: user.deptName || '未设置部门',
      tags: [
        ...(profile.roleGroup
          ? [{ color: 'blue', label: `角色：${profile.roleGroup}` }]
          : []),
        ...(profile.postGroup
          ? [{ color: 'cyan', label: `岗位：${profile.postGroup}` }]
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
    description="查看与维护您的账号资料、安全设置与第三方账号绑定"
    icon="icon-[lucide--user-round]"
  />
</template>
