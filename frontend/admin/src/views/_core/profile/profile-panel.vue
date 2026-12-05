<script setup lang="tsx">
import type { UserProfile } from '@/api/system/profile/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed } from 'vue';

import { uploadApi } from '@/api/core/upload';
import { userProfileUpdate } from '@/api/system/profile';
import { CropperAvatar } from '@/components/cropper';
import { preferences, usePreferences } from '@/core/preferences';
import { buildUUID, resolveAssetUrl } from '@/utils';
import { formatDateTime } from '@mud/foundation';
import { ProfileSummaryCard } from '@mud/shell/profile';
import { useI18n } from '@mud/ui/locales';
import { Tag, Tooltip } from 'antdv-next';

const props = defineProps<{ profile?: UserProfile }>();

const emit = defineEmits<{
  // 头像上传完毕
  uploadFinish: [];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string) => string;
};

const avatar = computed(
  () =>
    resolveAssetUrl(props.profile?.user.avatarUrl) ||
    preferences.app.defaultAvatar,
);

/**
 * 头像上传：先上传到 OSS → 拿到 ossId → 更新个人信息
 */
async function handleAvatarUpload({
  file,
  filename,
}: {
  file: Blob;
  filename: string;
}) {
  // Blob 转 File（OSS 上传需要 File 类型 / 文件名）
  const uploadFile = filename
    ? new File([file], filename)
    : new File([file], `${buildUUID()}.png`);

  // 1. 上传到 OSS
  const result = await uploadApi(uploadFile);

  // 2. 用 ossId 更新个人信息
  await userProfileUpdate({ avatar: result.ossId });

  // 3. 返回 url 供 cropper 预览
  return { url: result.url };
}

const { isDark } = usePreferences();
const poetrySrc = computed(() => {
  const color = isDark.value ? 'white' : 'gray';
  return `https://v2.jinrishici.com/one.svg?font-size=12&color=${color}`;
});

const items = computed<DescriptionsProps['items']>(() => {
  if (!props.profile) {
    return [];
  }
  const { profile } = props;
  return [
    {
      content: profile.user.userName,
      label: t('pages.core.profile.account'),
    },
    {
      content: profile.user.phoneNumber || t('pages.core.profile.phoneUnbound'),
      label: t('pages.core.profile.phone'),
    },
    {
      content: profile.user.email || t('pages.core.profile.emailUnbound'),
      label: t('pages.core.profile.email'),
    },
    {
      content: (
        <div class="flex flex-wrap gap-1">
          <Tag color="processing">
            {profile.user.deptName ?? t('pages.core.profile.deptUnassigned')}
          </Tag>
          {profile.postGroup && (
            <Tag color="processing">{profile.postGroup}</Tag>
          )}
        </div>
      ),
      label: t('pages.core.profile.dept'),
    },
    {
      content: formatDateTime(profile.user.loginDate) || '—',
      label: t('pages.core.profile.lastLogin'),
    },
  ];
});
</script>

<template>
  <ProfileSummaryCard
    :items="(items as any)"
    :loading="!profile"
    :name="profile?.user.nickName ?? $t('pages.core.profile.unknown')"
    class="w-full lg:h-full lg:w-[320px] lg:shrink-0 xl:w-[360px]"
  >
    <template #avatar>
      <Tooltip :title="$t('pages.core.profile.uploadAvatar')">
        <CropperAvatar
          :show-btn="false"
          :upload-api="handleAvatarUpload"
          :value="avatar"
          width="120"
          @change="emit('uploadFinish')"
        />
      </Tooltip>
    </template>
    <template #subtitle>
      <!-- https://www.jinrishici.com/doc/#image -->
      <img :src="poetrySrc" />
    </template>
  </ProfileSummaryCard>
</template>

<style lang="scss" scoped>
:deep(.ant-card-body) {
  height: 100%;
}
</style>
